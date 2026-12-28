using Pgnoli.Messages;
using Outcome = Pgnoli.Handlers.QueryResult.Outcome;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Handlers;

/// <summary>One dispatcher per connection. Await each operation before reading the next request.</summary>
public sealed class MessageDispatcher : IDisposable
{
    private readonly ProtocolStateMachine protocol;
    private readonly IMessageOutput output;
    private readonly StartupHandler startup;
    private readonly AuthenticationHandler authentication;
    private readonly SimpleQueryHandler simple;
    private readonly ExtendedQueryHandler extended;
    private int busy;
    private QueryCancellationRegistry.Registration? registration;

    /// <summary>Share across sessions when the host routes CancelRequest to this registry.</summary>
    public QueryCancellationRegistry? Cancellations { get; init; }

    public SessionContext? Session => protocol.Session;
    public AuthenticationResponse? ExpectedResponse => protocol.ExpectedResponse;

    public MessageDispatcher(IMessageOutput output, StartupHandler? startup = null,
        AuthenticationHandler? authentication = null, SimpleQueryHandler? simple = null,
        ExtendedQueryHandler? extended = null)
        : this(ProtocolVersions.V3_0, output, startup, authentication, simple, extended) { }

    public MessageDispatcher(ProtocolVersions versions, IMessageOutput output, StartupHandler? startup = null,
        AuthenticationHandler? authentication = null, SimpleQueryHandler? simple = null,
        ExtendedQueryHandler? extended = null)
    {
        protocol = new ProtocolStateMachine(versions);
        this.output = output ?? throw new ArgumentNullException(nameof(output));
        this.startup = startup ?? new();
        this.authentication = authentication ?? new();
        this.simple = simple ?? new();
        this.extended = extended ?? new();
    }

    /// <summary>Terminate ends the connection. CopyIn and CopyOut hand off to the host stream adapter.</summary>
    public ValueTask<ProtocolAction> DispatchAsync(Message request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunAsync(request, null, token);
    }

    /// <summary>After streaming, supply the final command result or failure without executing the query again.</summary>
    public ValueTask<ProtocolAction> EndCopyAsync(QueryResult result, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        return RunAsync(null, result, token);
    }

    private Telemetry.TraceScope TraceExchange(Message? request)
    {
        if (!Telemetry.Tracing) return default;
        return Telemetry.Trace(request switch
        {
            Startup or SslRequest => "pgnoli.startup",
            Query => "pgnoli.query",
            Sync when Session?.AwaitingSync == true => "pgnoli.recovery",
            null => "pgnoli.copy.end",
            _ when ExpectedResponse != null => "pgnoli.authentication",
            Terminate => "pgnoli.terminate",
            _ => "pgnoli.extended"
        }, request);
    }

    private bool ShouldFlush(ProtocolTransition step)
        => step.Action == ProtocolAction.Flush || ExpectedResponse != null ||
            step.Frames.FirstOrDefault() is ErrorResponse { Payload.SqlState: "57014" } ||
            step.Frames.LastOrDefault() is ReadyForQuery ||
            (step.Action == ProtocolAction.Terminate && step.Frames.Count > 0);

    private async ValueTask<ProtocolAction> RunAsync(Message? request, QueryResult? copy, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref busy, 1) != 0)
            throw new InvalidOperationException("Await the current dispatch before starting another.");
        using var exchange = TraceExchange(request);
        try
        {
            ProtocolTransition step;
            if (copy != null)
            {
                if (copy.Kind is not (Outcome.Complete or Outcome.Fail))
                    throw new ArgumentException("Expected COPY completion or failure.", nameof(copy));
                step = await FinishAsync(protocol.EndCopy().Action, copy, token);
            }
            else
            {
                var received = protocol.Receive(request!);
                step = Telemetry.Tracing
                    ? await HandleAsync(received, request!, token)
                    : await DispatchCoreAsync(received, request!, token);
            }

            if (step.IsError)
                exchange.Fail();
            exchange.Activity?.SetTag("awaiting_sync", Session?.AwaitingSync == true);
            foreach (var frame in step.Frames)
                await WriteAsync(frame, token);

            if (ShouldFlush(step))
            {
                token.ThrowIfCancellationRequested();
                await output.FlushAsync(token);
            }
            return step.Action;
        }
        catch (Exception error)
        {
            exchange.Fail(error);
            // A hook or write may have had partial effects. Never retry this connection.
            Dispose();
            throw;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private async ValueTask<ProtocolTransition> HandleAsync(ProtocolTransition step, Message request, CancellationToken token)
    {
        using var dispatch = Telemetry.Trace(step.Action == ProtocolAction.Authenticate
            ? "pgnoli.authenticate" : "pgnoli.dispatch", request);
        dispatch.Activity?.SetTag("action", step.Action.ToString());
        try
        {
            var result = await DispatchCoreAsync(step, request, token);
            if (result.IsError)
                dispatch.Fail();
            return result;
        }
        catch (Exception error)
        {
            dispatch.Fail(error);
            throw;
        }
    }

    private async ValueTask<ProtocolTransition> DispatchCoreAsync(ProtocolTransition step, Message request, CancellationToken token)
    {
        var session = Session!;
        switch (step.Action)
        {
            case ProtocolAction.NegotiateSsl:
                await startup.NegotiateSslAsync((SslRequest)request, token);
                token.ThrowIfCancellationRequested();
                return protocol.Succeed();
            case ProtocolAction.Authenticate:
                if (request is Startup login)
                {
                    foreach (var frame in step.Frames)
                        await WriteAsync(frame, token);
                    var error = await startup.StartAsync(session, login, token);
                    token.ThrowIfCancellationRequested();
                    if (error != null)
                        return protocol.Fail(error);
                }
                var decision = await authentication.AuthenticateAsync(session, request, token);
                token.ThrowIfCancellationRequested();
                var loginResult = decision.Apply(protocol);
                if (Cancellations == null || loginResult.Frames.LastOrDefault() is not ReadyForQuery)
                    return loginResult;
                if (loginResult.Frames.Any(frame => frame is BackendKeyData))
                    throw new InvalidOperationException("The cancellation registry supplies BackendKeyData.");
                registration = Cancellations.Register(session.ProtocolVersion);
                var frames = loginResult.Frames.ToList();
                frames.Insert(frames.Count - 1, registration.KeyData);
                return new(loginResult.Action, frames.ToArray());
            case ProtocolAction.ExecuteQuery:
            case ProtocolAction.ExecutePortal:
                return await ExecuteAsync(step.Action, request, token);
            case ProtocolAction.ParseStatement:
                var plan = await extended.PrepareAsync(session, (Parse)request, token);
                token.ThrowIfCancellationRequested();
                return plan.Error == null ? protocol.Prepared(plan.Fields, plan.ParameterTypes) : protocol.Fail(plan.Error);
            case ProtocolAction.BindParameters:
            case ProtocolAction.Close:
                var failure = request is Bind bind
                    ? await extended.BindAsync(session, bind, token)
                    : await extended.CloseAsync(session, (Close)request, token);
                token.ThrowIfCancellationRequested();
                return failure == null ? protocol.Succeed() : protocol.Fail(failure);
            case ProtocolAction.Describe:
                return await FinishAsync(step.Action, await extended.DescribeAsync(session, (Describe)request, token), token);
            default:
                return step;
        }
    }

    private async ValueTask<ProtocolTransition> ExecuteAsync(ProtocolAction action, Message request, CancellationToken connection)
    {
        var operation = registration?.Begin(connection);
        var token = operation?.Token ?? connection;
        var execute = request as Execute;
        QueryOutput? stream = null;
        QueryResult result;
        try
        {
            result = execute != null
                ? await extended.ExecuteAsync(Session!, execute, token)
                : await simple.ExecuteAsync(Session!, (Query)request, token);
            token.ThrowIfCancellationRequested();
            if (result.Producer != null)
            {
                stream = new QueryOutput(Session!, execute, output, token, connection);
                try { result = await result.Producer(stream, token); }
                finally { stream.Close(); }
                stream.CheckCompleted();
                if (result.Producer != null)
                    throw new InvalidOperationException("Expected a final query outcome.");
            }
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested &&
            !connection.IsCancellationRequested && stream?.WriteIncomplete != true)
        {
            return protocol.Fail(ErrorResponse.Error("57014", "canceling statement due to user request").Build());
        }
        finally { registration?.End(); }

        return await FinishAsync(action, result, connection);
    }

    private static void ValidateResult(ProtocolAction action, QueryResult result)
    {
        if ((result.Kind == Outcome.Suspend && action != ProtocolAction.ExecutePortal) ||
            (action == ProtocolAction.Describe && result.Kind is not (Outcome.Complete or Outcome.Fail)))
            throw new InvalidOperationException("Invalid outcome for the current request.");

        // Validate the entire batch before sending its first byte. Only simple queries
        // can contain multiple statements and therefore multiple command tags.
        for (int i = 0; i < result.Frames.Count; i++)
            if (!IsValidFrame(action, result.Frames[i], result.Kind, i == result.Frames.Count - 1))
                throw new InvalidOperationException($"Unexpected result frame for {action}.");
    }

    private static bool IsValidFrame(ProtocolAction action, Message frame, Outcome outcome, bool last)
        => action switch
        {
            ProtocolAction.Describe => frame is ParameterDescription or RowDescription or NoData,
            ProtocolAction.ExecutePortal => frame is DataRow ||
                (last && outcome == Outcome.Complete && frame is CommandComplete or EmptyQueryResponse),
            _ => frame is RowDescription or DataRow or CommandComplete or EmptyQueryResponse
        };

    private async ValueTask<ProtocolTransition> FinishAsync(ProtocolAction action, QueryResult result, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (result.Producer != null)
            throw new InvalidOperationException("Only Query and Execute can stream results.");
        if (result.CopyAdapter is { } adapter)
            result = await RunCopyAsync(result.Kind, adapter, token);
        ValidateResult(action, result);
        foreach (var frame in result.Frames)
            await WriteAsync(frame, token);

        token.ThrowIfCancellationRequested();
        return result.Kind switch
        {
            Outcome.Complete => protocol.Succeed(),
            Outcome.Fail => protocol.Fail(result.Error!),
            Outcome.Suspend => protocol.Suspend(),
            Outcome.CopyIn => protocol.BeginCopy(ProtocolAction.CopyIn),
            Outcome.CopyOut => protocol.BeginCopy(ProtocolAction.CopyOut),
            _ => throw new InvalidOperationException()
        };
    }

    private async ValueTask<QueryResult> RunCopyAsync(Outcome kind,
        Func<IMessageOutput, CancellationToken, ValueTask<QueryResult>> adapter, CancellationToken token)
    {
        var importing = kind == Outcome.CopyIn;
        using var transfer = Telemetry.Trace(importing ? "pgnoli.copy.in" : "pgnoli.copy.out");
        try
        {
            protocol.BeginCopy(importing ? ProtocolAction.CopyIn : ProtocolAction.CopyOut);
            var result = await adapter(output, token);
            token.ThrowIfCancellationRequested();
            if (result.Kind is not (Outcome.Complete or Outcome.Fail))
                throw new InvalidOperationException("Expected COPY completion or failure.");
            if (result.Kind == Outcome.Fail)
                transfer.Fail();
            protocol.EndCopy();
            return result;
        }
        catch (Exception error)
        {
            transfer.Fail(error);
            throw;
        }
    }

    private ValueTask WriteAsync(Message frame, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return output.WriteAsync(frame, token);
    }

    public void Dispose()
    {
        registration?.Dispose();
        registration = null;
        protocol.Dispose();
    }
}

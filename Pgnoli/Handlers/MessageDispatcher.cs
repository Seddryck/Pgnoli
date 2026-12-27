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
    private readonly ProtocolStateMachine protocol = new();
    private readonly IMessageOutput output;
    private readonly StartupHandler startup;
    private readonly AuthenticationHandler authentication;
    private readonly SimpleQueryHandler simple;
    private readonly ExtendedQueryHandler extended;
    private int busy;

    public SessionContext? Session => protocol.Session;
    public AuthenticationResponse? ExpectedResponse => protocol.ExpectedResponse;

    public MessageDispatcher(IMessageOutput output, StartupHandler? startup = null,
        AuthenticationHandler? authentication = null, SimpleQueryHandler? simple = null,
        ExtendedQueryHandler? extended = null)
    {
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

    private async ValueTask<ProtocolAction> RunAsync(Message? request, QueryResult? copy, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref busy, 1) != 0)
            throw new InvalidOperationException("Await the current dispatch before starting another.");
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
                step = await HandleAsync(protocol.Receive(request!), request!, token);

            foreach (var frame in step.Frames)
                await WriteAsync(frame, token);

            if (step.Action == ProtocolAction.Flush || ExpectedResponse != null ||
                step.Frames.LastOrDefault() is ReadyForQuery ||
                (step.Action == ProtocolAction.Terminate && step.Frames.Count > 0))
            {
                token.ThrowIfCancellationRequested();
                await output.FlushAsync(token);
            }
            return step.Action;
        }
        catch
        {
            // A hook or write may have had partial effects. Never retry this connection.
            Dispose();
            throw;
        }
        finally { Volatile.Write(ref busy, 0); }
    }

    private async ValueTask<ProtocolTransition> HandleAsync(ProtocolTransition step, Message request, CancellationToken token)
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
                    var error = await startup.StartAsync(session, login, token);
                    token.ThrowIfCancellationRequested();
                    if (error != null)
                        return protocol.Fail(error);
                }
                var decision = await authentication.AuthenticateAsync(session, request, token);
                token.ThrowIfCancellationRequested();
                return decision.Apply(protocol);
            case ProtocolAction.ExecuteQuery:
                return await FinishAsync(step.Action, await simple.ExecuteAsync(session, (Query)request, token), token);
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
            case ProtocolAction.ExecutePortal:
                return await FinishAsync(step.Action, await extended.ExecuteAsync(session, (Execute)request, token), token, (Execute)request);
            default:
                return step;
        }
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

    private async ValueTask<ProtocolTransition> FinishAsync(ProtocolAction action, QueryResult result, CancellationToken token, Execute? execute = null)
    {
        token.ThrowIfCancellationRequested();
        if (result.Producer != null)
        {
            if (action is not (ProtocolAction.ExecuteQuery or ProtocolAction.ExecutePortal))
                throw new InvalidOperationException("Only Query and Execute can stream results.");

            var stream = new QueryOutput(Session!, execute, output, token);
            try { result = await result.Producer(stream, token); }
            finally { stream.Close(); }
            stream.CheckCompleted();
            token.ThrowIfCancellationRequested();
            if (result.Producer != null)
                throw new InvalidOperationException("Expected a final query outcome.");
        }
        if (result.CopyAdapter != null)
        {
            protocol.BeginCopy(result.Kind == Outcome.CopyIn ? ProtocolAction.CopyIn : ProtocolAction.CopyOut);
            result = await result.CopyAdapter(output, token);
            token.ThrowIfCancellationRequested();
            if (result.Kind is not (Outcome.Complete or Outcome.Fail))
                throw new InvalidOperationException("Expected COPY completion or failure.");
            protocol.EndCopy();
        }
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

    private ValueTask WriteAsync(Message frame, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return output.WriteAsync(frame, token);
    }

    public void Dispose() => protocol.Dispose();
}

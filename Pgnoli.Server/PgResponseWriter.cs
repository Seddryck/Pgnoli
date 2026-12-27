using System.Runtime.CompilerServices;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;

namespace Pgnoli.Server;

/// <summary>One sequential response per Query or Execute. The dispatcher owns recovery and readiness.</summary>
public sealed class PgResponseWriter
{
    private readonly QueryOutput output;
    private readonly Portal? portal;
    private PgResultSet? active;
    private QueryResult? outcome;
    private bool terminal;
    private Telemetry.TraceScope resultTrace;

    // A rebind creates a new portal. Closing or dropping a portal releases its count.
    private sealed class Progress { public ulong Count; }
    private static readonly ConditionalWeakTable<Portal, Progress> suspended = new();

    private PgResponseWriter(QueryOutput output)
    {
        this.output = output;
        if (output.Execute is { } execute)
            portal = output.Session.GetPortal(execute.Payload.Name);
    }

    /// <summary>Return this result from a simple or extended query handler.</summary>
    public static QueryResult Stream(Func<PgResponseWriter, CancellationToken, ValueTask> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        return QueryResult.Stream(async (output, token) =>
        {
            var response = new PgResponseWriter(output);
            using var trace = Telemetry.Trace("pgnoli.response");
            try
            {
                await write(response, token);
                response.terminal = true;
                if (response.outcome?.Error != null)
                    trace.Fail();
                return response.outcome ?? throw new InvalidOperationException("The response was not completed.");
            }
            catch (Exception error)
            {
                response.resultTrace.Fail(error);
                trace.Fail(error);
                throw;
            }
            finally { response.EndResult(); }
        });
    }

    private void EndResult()
    {
        resultTrace.Activity?.SetTag("rows", (long)(active?.RowsWritten ?? 0));
        resultTrace.Dispose();
        resultTrace = default;
    }

    internal SessionContext Session => output.Session;
    internal int Limit => output.Execute?.Payload.MaxRowCount ?? 0;

    private void CheckIdle()
    {
        if (terminal || active != null)
            throw new InvalidOperationException("The response has ended or a result is open.");
    }

    public PgResultBuilder ResultSet() => new(this);

    /// <summary>Use the exact schema and formats supplied by the bound portal.</summary>
    public ValueTask<PgResultSet> BeginPortalAsync(CancellationToken token = default)
        => BeginAsync(null, token);

    internal async ValueTask<PgResultSet> BeginAsync(RowDescription? schema, CancellationToken token)
    {
        CheckIdle();
        token.ThrowIfCancellationRequested();
        if (portal == null && schema == null)
            throw new InvalidOperationException("A simple query requires a schema.");
        if (portal != null && schema != null &&
            !portal.Fields.Select(f => f.PgType.DataTypeObjectId)
                .SequenceEqual(schema.Payload.Fields.Select(f => f.PgType.DataTypeObjectId)))
            throw new ArgumentException("The result types differ from the portal.");

        var fields = portal?.Fields ?? schema!.Payload.Fields;
        if (fields.Count == 0)
            throw new ArgumentException("Expected at least one result column.");
        var rows = Session.UseRows(fields);
        outcome = null;
        resultTrace = Telemetry.Trace("pgnoli.result");
        active = new PgResultSet(this, rows);
        if (portal == null)
            await output.WriteAsync(schema!, token);
        return active;
    }

    internal ValueTask WriteAsync(DataRow row, CancellationToken token)
        => output.WriteAsync(row, token);

    internal ValueTask FinishAsync(ulong count, bool suspend, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        EndResult();
        if (portal != null)
        {
            var progress = suspended.GetOrCreateValue(portal);
            count = checked(count + progress.Count);
            if (suspend)
            {
                progress.Count = count;
                terminal = true;
                outcome = QueryResult.Suspend();
                return default;
            }
            suspended.Remove(portal);
        }
        active = null;
        return CompleteAsync("SELECT", count, token);
    }

    public ValueTask CompleteAsync(string tag, CancellationToken token = default)
        => CommandAsync(CommandComplete.Create(tag), token);

    public ValueTask CompleteAsync(string tag, int count, CancellationToken token = default)
        => CommandAsync(CommandComplete.Create(tag, count), token);

    public ValueTask CompleteAsync(string tag, ulong count, CancellationToken token = default)
        => CommandAsync(CommandComplete.Create(tag, count), token);

    private async ValueTask CommandAsync(CommandComplete command, CancellationToken token)
    {
        CheckIdle();
        token.ThrowIfCancellationRequested();
        if (portal != null)
        {
            terminal = true;
            outcome = QueryResult.Complete(command);
            return;
        }
        outcome = null;
        await output.WriteAsync(command, token);
        outcome = QueryResult.Complete();
    }

    /// <summary>End the response. The dispatcher delivers the error once, including after partial rows.</summary>
    public ValueTask ErrorAsync(string sqlState, string message, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (terminal)
            throw new InvalidOperationException("The response has ended.");
        resultTrace.Fail();
        active?.End();
        if (portal != null)
            suspended.Remove(portal);
        outcome = QueryResult.Fail(ErrorResponse.Error(sqlState, message).Build());
        terminal = true;
        return default;
    }

    public async ValueTask WriteScalarAsync<T>(string name, T value, CancellationToken token = default)
    {
        await using var result = await ResultSet().With<T>(name).BeginAsync(token);
        await result.WriteRowAsync(token, (object?)value);
        await result.CompleteAsync(token);
    }

    public async ValueTask WriteResultAsync<T>(IEnumerable<T> source, Action<PgProjection<T>> configure,
        CancellationToken token = default)
    {
        var projection = new PgProjection<T>(ResultSet());
        configure(projection);
        await using var result = await projection.Schema.BeginAsync(token);
        foreach (var item in source)
        {
            token.ThrowIfCancellationRequested();
            await result.WriteRowAsync(token, projection.Values(item));
        }
        await result.CompleteAsync(token);
    }

    public async ValueTask WriteResultAsync<T>(IAsyncEnumerable<T> source, Action<PgProjection<T>> configure,
        CancellationToken token = default)
    {
        var projection = new PgProjection<T>(ResultSet());
        configure(projection);
        await using var result = await projection.Schema.BeginAsync(token);
        await foreach (var item in source.WithCancellation(token))
        {
            token.ThrowIfCancellationRequested();
            await result.WriteRowAsync(token, projection.Values(item));
        }
        await result.CompleteAsync(token);
    }
}

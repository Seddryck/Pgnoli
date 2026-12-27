using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Handlers;

/// <summary>Sequential output scoped to one Query or Execute callback.</summary>
public sealed class QueryOutput
{
    private readonly IMessageOutput sink;
    private readonly CancellationToken cancellation, connection;
    private bool available = true;
    private bool closed;

    public SessionContext Session { get; }
    public Execute? Execute { get; }

    internal QueryOutput(SessionContext session, Execute? execute, IMessageOutput sink, CancellationToken cancellation, CancellationToken connection)
        => (Session, Execute, this.sink, this.cancellation, this.connection) = (session, execute, sink, cancellation, connection);

    /// <summary>Await each write. Return extended command tags and all errors with the final QueryResult.</summary>
    public async ValueTask WriteAsync(Message frame, CancellationToken token = default)
    {
        if (closed || !available)
            throw new InvalidOperationException("The query output is closed or busy.");
        available = false;
        cancellation.ThrowIfCancellationRequested();
        if (frame is not DataRow && (Execute != null || frame is not (RowDescription or CommandComplete or EmptyQueryResponse)))
            throw new InvalidOperationException("Unexpected streaming result frame.");
        // A query cancel may stop before a frame, never halfway through a transport write.
        await sink.WriteAsync(frame, token == default || token == cancellation ? connection : token);
        available = true;
    }

    internal void Close() => closed = true;

    internal void CheckCompleted()
    {
        if (!available)
            throw new InvalidOperationException("A streaming write failed or is still pending.");
    }
}

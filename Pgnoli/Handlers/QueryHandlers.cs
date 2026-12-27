using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Handlers;

/// <summary>Host result frames precede the protocol outcome. Include command tags for completed statements.</summary>
public sealed class QueryResult
{
    internal enum Outcome { Complete, Fail, Suspend, CopyIn, CopyOut, Stream }
    internal Outcome Kind { get; }
    internal IReadOnlyList<Message> Frames { get; }
    internal ErrorResponse? Error { get; }

    private QueryResult(Outcome kind, Message[] frames, ErrorResponse? error = null)
        => (Kind, Frames, Error) = (kind, frames.ToArray(), error);

    internal Func<IMessageOutput, CancellationToken, ValueTask<QueryResult>>? CopyAdapter { get; private init; }
    internal Func<QueryOutput, CancellationToken, ValueTask<QueryResult>>? Producer { get; private init; }

    /// <summary>Stream a Query or Execute, then return one final outcome to the dispatcher.</summary>
    public static QueryResult Stream(Func<QueryOutput, CancellationToken, ValueTask<QueryResult>> producer)
        => new(Outcome.Stream, Array.Empty<Message>()) { Producer = producer ?? throw new ArgumentNullException(nameof(producer)) };

    public static QueryResult Complete(params Message[] frames) => new(Outcome.Complete, frames);
    public static QueryResult Fail(ErrorResponse error, params Message[] preceding)
        => new(Outcome.Fail, preceding, error ?? throw new ArgumentNullException(nameof(error)));
    public static QueryResult Suspend(params Message[] rows) => new(Outcome.Suspend, rows);

    /// <summary>Run an import inside dispatch. The adapter owns the COPY exchange until completion or error.</summary>
    public static QueryResult CopyIn(Func<IMessageOutput, CancellationToken, ValueTask<QueryResult>> import)
        => new(Outcome.CopyIn, Array.Empty<Message>()) { CopyAdapter = import ?? throw new ArgumentNullException(nameof(import)) };

    public static QueryResult CopyIn() => new(Outcome.CopyIn, Array.Empty<Message>());

    /// <summary>Run a COPY adapter inside dispatch. Write only COPY frames and return one completion or error.</summary>
    public static QueryResult CopyOut(Func<IMessageOutput, CancellationToken, ValueTask<QueryResult>> export)
        => new(Outcome.CopyOut, Array.Empty<Message>()) { CopyAdapter = export ?? throw new ArgumentNullException(nameof(export)) };

    public static QueryResult CopyOut() => new(Outcome.CopyOut, Array.Empty<Message>());
}

public class SimpleQueryHandler
{
    public virtual ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        => new(QueryResult.Fail(ErrorResponse.Error("0A000", "Simple queries are not supported").Build()));
}

public sealed record Preparation(IEnumerable<FieldDescription> Fields, IEnumerable<int>? ParameterTypes = null,
    ErrorResponse? Error = null);

public class ExtendedQueryHandler
{
    public virtual ValueTask<Preparation> PrepareAsync(SessionContext session, Parse parse, CancellationToken token)
        => new(new Preparation(Array.Empty<FieldDescription>()));

    public virtual ValueTask<ErrorResponse?> BindAsync(SessionContext session, Bind bind, CancellationToken token)
        => default;

    public virtual ValueTask<ErrorResponse?> CloseAsync(SessionContext session, Close close, CancellationToken token)
        => default;

    public virtual ValueTask<QueryResult> DescribeAsync(SessionContext session, Describe describe, CancellationToken token)
    {
        var target = describe.Payload;
        var frames = new List<Message>();
        IReadOnlyList<FieldDescription> fields;
        if (target.PortalType == PortalType.PreparedStatement)
        {
            var statement = session.GetStatement(target.Name);
            var parameters = new ParameterDescription.ParameterDescriptionBuilder();
            foreach (var oid in statement.ParameterTypes)
                parameters.With(oid);
            frames.Add(parameters.Build());
            fields = statement.Fields;
        }
        else
            fields = session.GetPortal(target.Name).Fields;

        if (fields.Count == 0)
            frames.Add(NoData.Create());
        else
        {
            var schema = RowDescription.Using(session.Registry);
            foreach (var field in fields)
                schema.With(field);
            frames.Add(schema.Build());
        }
        return new(QueryResult.Complete(frames.ToArray()));
    }

    /// <summary>Keep the execution cursor keyed by the bound portal until completion or close.</summary>
    public virtual ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
        => new(QueryResult.Fail(ErrorResponse.Error("0A000", "Portal execution is not supported").Build()));
}

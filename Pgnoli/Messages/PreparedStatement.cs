using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Messages;

/// <summary>A statement snapshot. Statement descriptions always use text format codes.</summary>
public sealed class PreparedStatement
{
    public Parse.ParsePayload Parse { get; }
    public IReadOnlyList<int> ParameterTypes { get; }
    public IReadOnlyList<FieldDescription> Fields { get; }
    internal bool HasResolvedTypes { get; }

    internal PreparedStatement(Parse.ParsePayload parse, IEnumerable<FieldDescription> results,
        IEnumerable<int>? resolvedParameterTypes)
    {
        Parse = parse;
        HasResolvedTypes = resolvedParameterTypes != null;
        ParameterTypes = resolvedParameterTypes == null ? parse.ParameterTypes
            : Array.AsReadOnly(resolvedParameterTypes.ToArray());
        if (ParameterTypes.Count < parse.ParameterCount)
            throw new ArgumentException("Missing resolved parameter types.", nameof(resolvedParameterTypes));
        Fields = Array.AsReadOnly(results.Select(f => f with { FormatCode = EncodingFormat.Text }).ToArray());
    }
}

/// <summary>A bound snapshot. The host retains the execution cursor across suspensions.</summary>
public sealed class Portal
{
    public PreparedStatement Statement { get; }
    public Bind.BindPayload Binding { get; }
    public IReadOnlyList<FieldDescription> Fields { get; }
    public bool IsSuspended { get; internal set; }

    internal Portal(PreparedStatement statement, Bind.BindPayload bind)
    {
        Statement = statement;
        Binding = bind;
        // Parse can omit OIDs for parameters the host infers.
        if (bind.Parameters.Count < statement.ParameterTypes.Count ||
            (statement.HasResolvedTypes && bind.Parameters.Count != statement.ParameterTypes.Count))
            throw new ArgumentException("Parameter count does not match the statement.", nameof(bind));

        var formats = bind.ResultsFormat.GetAll();
        if (formats.Length > 1 && formats.Length != statement.Fields.Count)
            throw new ArgumentException("Expected a format per result column.", nameof(bind));
        if (formats.Any(f => !Enum.IsDefined(f)) || bind.Parameters.Any(p => !Enum.IsDefined(p.EncodingFormat)))
            throw new NotSupportedException("Only text and binary formats are supported.");
        Fields = Array.AsReadOnly(statement.Fields.Select((field, i) => field with
        {
            FormatCode = formats.Length == 0 ? EncodingFormat.Text : formats[formats.Length == 1 ? 0 : i]
        }).ToArray());
    }
}

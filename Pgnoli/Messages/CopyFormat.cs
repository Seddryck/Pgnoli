namespace Pgnoli.Messages;

/// <summary>Overall COPY format and the ordered column formats advertised by the server.</summary>
public sealed class CopyFormat
{
    public EncodingFormat Overall { get; }
    public IReadOnlyList<EncodingFormat> Columns { get; }

    public CopyFormat(EncodingFormat overall, params EncodingFormat[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (overall is not (EncodingFormat.Text or EncodingFormat.Binary))
            throw new ArgumentOutOfRangeException(nameof(overall));
        if (columns.Length > short.MaxValue || columns.Any(c => c is not (EncodingFormat.Text or EncodingFormat.Binary)))
            throw new ArgumentException("Invalid COPY column formats.", nameof(columns));
        Overall = overall;
        Columns = Array.AsReadOnly(columns.ToArray());
    }
}

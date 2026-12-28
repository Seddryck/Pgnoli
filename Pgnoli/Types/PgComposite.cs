namespace Pgnoli.Types;

/// <summary>Ordered fields of one registered composite. A null element represents SQL NULL.</summary>
public sealed class PgComposite
{
    public int Oid { get; }
    public IReadOnlyList<object?> Values { get; }

    public PgComposite(int oid, params object?[] values)
        => (Oid, Values) = (oid, Array.AsReadOnly(values.ToArray()));
}

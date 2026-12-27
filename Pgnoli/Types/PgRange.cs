namespace Pgnoli.Types;

/// <summary>A null endpoint denotes an unbounded side. Use Empty for an empty range.</summary>
public sealed record PgRange
{
    public int SubtypeOid { get; }
    public object? Lower { get; }
    public object? Upper { get; }
    public bool LowerInclusive { get; }
    public bool UpperInclusive { get; }
    public bool IsEmpty { get; private init; }

    public PgRange(int subtypeOid, object? lower, object? upper,
        bool lowerInclusive = true, bool upperInclusive = false)
    {
        SubtypeOid = subtypeOid;
        Lower = lower;
        Upper = upper;
        LowerInclusive = lower != null && lowerInclusive;
        UpperInclusive = upper != null && upperInclusive;
    }

    public static PgRange Empty(int subtypeOid) => new(subtypeOid, null, null) { IsEmpty = true };
}

/// <summary>Ordered range members as supplied, without merging or sorting.</summary>
public sealed record PgMultirange
{
    public int SubtypeOid { get; }
    public IReadOnlyList<PgRange> Ranges { get; }

    public PgMultirange(int subtypeOid, IEnumerable<PgRange> ranges)
    {
        SubtypeOid = subtypeOid;
        Ranges = Array.AsReadOnly(ranges.ToArray());
        if (Ranges.Any(r => r?.SubtypeOid != subtypeOid))
            throw new ArgumentException("All ranges must have the same subtype.", nameof(ranges));
    }

    public bool Equals(PgMultirange? other)
        => other != null && SubtypeOid == other.SubtypeOid && Ranges.SequenceEqual(other.Ranges);

    public override int GetHashCode() => HashCode.Combine(SubtypeOid, Ranges.Count);
}

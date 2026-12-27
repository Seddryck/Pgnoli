namespace Pgnoli.Types;

/// <summary>A rectangular PostgreSQL array in row-major order. Null entries represent SQL NULL.</summary>
public sealed class PgArray
{
    internal const int MaxRank = 6;
    public int ElementOid { get; }
    public IReadOnlyList<int> Dimensions { get; }
    public IReadOnlyList<int> LowerBounds { get; }
    public IReadOnlyList<object?> Values { get; }

    /// <summary>Omit bounds for one-based indexing. Use empty dimensions and values for an empty array.</summary>
    public PgArray(int elementOid, IEnumerable<int> dimensions, IEnumerable<object?> values,
        IEnumerable<int>? lowerBounds = null)
    {
        ElementOid = elementOid;
        Dimensions = Array.AsReadOnly(dimensions.ToArray());
        LowerBounds = Array.AsReadOnly(lowerBounds?.ToArray() ?? Enumerable.Repeat(1, Dimensions.Count).ToArray());
        int count = ElementCount(Dimensions, LowerBounds);
        Values = Array.AsReadOnly(values.ToArray());
        if (Values.Count != count)
            throw new ArgumentException("Element count must match the product of the dimensions.", nameof(values));
    }

    internal static int ElementCount(IReadOnlyList<int> dimensions, IReadOnlyList<int> bounds)
    {
        if (dimensions.Count > MaxRank || dimensions.Count != bounds.Count)
            throw new ArgumentException("Expected up to six dimensions with matching lower bounds.");

        int count = dimensions.Count == 0 ? 0 : 1;
        for (int i = 0; i < dimensions.Count; i++)
        {
            int length = dimensions[i];
            if (length <= 0 || (long)bounds[i] + length > int.MaxValue || count > int.MaxValue / length)
                throw new ArgumentException("Invalid array length, bounds or dimension product.");
            count *= length;
        }
        return count;
    }
}

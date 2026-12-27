namespace Pgnoli.Types.PgTypes;

/// <summary>Variable-width array metadata with the scalar element mapping.</summary>
public sealed class PgArrayType : PgType
{
    public PgType ElementType { get; }

    internal PgArrayType(int oid, PgType elementType, int modifier = -1)
        : base(oid, -1, modifier) => ElementType = elementType;
}

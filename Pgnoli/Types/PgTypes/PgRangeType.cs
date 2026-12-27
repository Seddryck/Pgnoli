namespace Pgnoli.Types.PgTypes;

public sealed class PgRangeType : PgType
{
    public PgType Subtype { get; }

    internal PgRangeType(int oid, PgType subtype) : base(oid, -1, -1) => Subtype = subtype;
}

public sealed class PgMultirangeType : PgType
{
    public PgRangeType RangeType { get; }

    internal PgMultirangeType(int oid, PgRangeType rangeType) : base(oid, -1, -1) => RangeType = rangeType;
}

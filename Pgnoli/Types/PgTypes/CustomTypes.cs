namespace Pgnoli.Types.PgTypes;

public sealed class PgEnumType<T> : PgType where T : struct, Enum
{
    public IReadOnlyDictionary<T, string> Labels { get; }

    internal PgEnumType(int oid, Dictionary<T, string> labels) : base(oid, 4, -1)
        => Labels = new System.Collections.ObjectModel.ReadOnlyDictionary<T, string>(labels);
}

public sealed class PgDomainType : PgType
{
    public PgType BaseType { get; }

    internal PgDomainType(int oid, PgType baseType)
        : base(oid, baseType.DataTypeSize, -1) => BaseType = baseType;
}

public sealed class PgCompositeType : PgType
{
    public IReadOnlyList<PgType> Fields { get; }

    internal PgCompositeType(int oid, PgType[] fields)
        : base(oid, -1, -1) => Fields = Array.AsReadOnly(fields);
}

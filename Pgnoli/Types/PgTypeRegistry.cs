using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using Pgnoli.Messages;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.PgTypes;
using Pgnoli.Types.TypeHandlers;
using Binary = Pgnoli.Types.TypeHandlers.Binary;
using Text = Pgnoli.Types.TypeHandlers.Text;

namespace Pgnoli.Types;

/// <summary>Configure a registry before sharing it with readers or writers.</summary>
public sealed class PgTypeRegistry
{
    internal static PgTypeRegistry BuiltIns { get; } = new();

    internal sealed record Mapping(Type Clr, PgType Type, Func<IDateStyle, int, ITypeHandler>? Text, Func<int, ITypeHandler>? Binary);
    private readonly Dictionary<int, Mapping> mappings = new();
    private readonly Dictionary<Type, PgType> defaults = new();

    internal IEnumerable<Mapping> Registrations => mappings.Values.OrderBy(m => m.Type.DataTypeObjectId);

    public PgTypeRegistry()
    {
        Register<PgTsVector>(new PgType(3614, -1, -1),
            _ => new Text.ValueHandler<PgTsVector>(Text.FullTextParser.Format, Text.FullTextParser.ParseVector),
            () => new Binary.PayloadHandler<PgTsVector>(Binary.FullTextBinary.Encode, Binary.FullTextBinary.DecodeVector));
        Register<PgTsQuery>(new PgType(3615, -1, -1),
            _ => new Text.ValueHandler<PgTsQuery>(Text.FullTextParser.Format, Text.FullTextParser.ParseQuery),
            () => new Binary.PayloadHandler<PgTsQuery>(Binary.FullTextBinary.Encode, Binary.FullTextBinary.DecodeQuery));
        Register<PgMoney>(new PgType(790, 8, -1), _ => new Text.ValueHandler<PgMoney>(MoneyCodec.Format, MoneyCodec.Parse),
            () => new Binary.PayloadHandler<PgMoney>(MoneyCodec.Encode, bytes => new(BinaryPrimitives.ReadInt64BigEndian(bytes)), 8));
        RegisterIdentifier(26, defaultForClr: true);
        RegisterIdentifier(24); // regproc
        RegisterIdentifier(2202); // regprocedure
        RegisterIdentifier(2203); // regoper
        RegisterIdentifier(2204); // regoperator
        RegisterIdentifier(2205); // regclass
        RegisterIdentifier(2206); // regtype
        RegisterIdentifier(3734); // regconfig
        RegisterIdentifier(3769); // regdictionary
        RegisterIdentifier(4089); // regnamespace
        RegisterIdentifier(4096); // regrole
        RegisterIdentifier(4191); // regcollation

        Register<Guid>(new Uuid(), _ => new Text.ValueHandler<Guid>(v => v.ToString("D"), s => Guid.ParseExact(s, "D")),
            () => new Binary.PayloadHandler<Guid>(UuidCodec.Encode, UuidCodec.Decode, 16));
        Register<byte[]>(new PgType(17, -1, -1), _ => new Text.ByteaTypeHandler(),
            () => new Binary.PayloadHandler<byte[]>(bytes => bytes, bytes => bytes));
        Register<string>(new PgType(19, 64, -1), _ => new Text.ValueHandler<string>(ValidateName, ValidateName),
            () => new Binary.PayloadHandler<string>(s => Utf8.GetBytes(ValidateName(s)),
                bytes => ValidateName(Utf8.GetString(bytes))), defaultForClr: false);
        Register<PgJson>(new PgType(114, -1, -1), _ => new Text.ValueHandler<PgJson>(v => v.Value, s => new(s)),
            () => new Binary.PayloadHandler<PgJson>(v => Utf8.GetBytes(v.Value), bytes => new(Utf8.GetString(bytes))));
        Register<PgXml>(new PgType(142, -1, -1), _ => new Text.ValueHandler<PgXml>(v => v.Value, s => new(s)),
            () => new Binary.PayloadHandler<PgXml>(v => Utf8.GetBytes(v.Value), bytes => new(Utf8.GetString(bytes))));
        Register<PgJsonb>(new PgType(3802, -1, -1), _ => new Text.ValueHandler<PgJsonb>(v => v.Value, s => new(s)),
            () => new Binary.PayloadHandler<PgJsonb>(v => Utf8.GetBytes("\u0001" + v.Value),
                bytes => bytes.Length > 0 && bytes[0] == 1 ? new(Utf8.GetString(bytes.AsSpan(1)))
                    : throw new InvalidDataException("Missing or unsupported jsonb version.")));
        Register<PgJsonPath>(new PgType(4072, -1, -1), _ => new Text.ValueHandler<PgJsonPath>(v => v.Value, s => new(s)),
            () => new Binary.PayloadHandler<PgJsonPath>(v => Utf8.GetBytes("\u0001" + v.Value),
                bytes => bytes.Length > 0 && bytes[0] == 1 ? new(Utf8.GetString(bytes.AsSpan(1)))
                    : throw new InvalidDataException("Missing or unsupported jsonpath version.")));
        RegisterBits<PgBit>(1560, bits => new(bits));
        RegisterBits<PgVarbit>(1562, bits => new(bits));
        RegisterNetwork<PgInet>(869, (address, prefix) => new(address, prefix));
        RegisterNetwork<PgCidr>(650, (address, prefix) => new(address, prefix));
        RegisterMac<PgMacaddr>(829, 6, v => v.Address, address => new(address));
        RegisterMac<PgMacaddr8>(774, 8, v => v.Address, address => new(address));
        Register<string>(new Varchar(), _ => new Text.StringTypeHandler(), () => new Binary.StringTypeHandler());
        Register<char>(new InternalChar(), _ => new Text.ValueHandler<char>(InternalCharCodec.Format, InternalCharCodec.Parse),
            () => new Binary.PayloadHandler<char>(v => new[] { checked((byte)v) }, bytes => (char)bytes[0], 1),
            defaultForClr: false);
        var bpchar = new BpChar();
        defaults.Add(typeof(char), bpchar);
        mappings.Add(bpchar.DataTypeObjectId, new Mapping(typeof(char), bpchar,
            (_, modifier) => modifier == BpChar.SingleCharacter
                ? new Text.CharTypeHandler()
                : new Text.StringTypeHandler(ValidateText),
            modifier => modifier == BpChar.SingleCharacter
                ? new Binary.CharTypeHandler()
                : new Binary.StringTypeHandler(ValidateText)));
        Register<bool>(new Bool(), _ => new Text.BooleanTypeHandler(), () => new Binary.BooleanTypeHandler());
        Register<short>(new Smallint(), _ => new Text.ShortTypeHandler(), () => new Binary.ShortTypeHandler());
        Register<int>(new Int(), _ => new Text.IntTypeHandler(), () => new Binary.IntTypeHandler());
        Register<long>(new Bigint(), _ => new Text.LongTypeHandler(), () => new Binary.LongTypeHandler());
        Register<float>(new Real(), _ => new Text.SingleTypeHandler(), () => new Binary.SingleTypeHandler());
        Register<double>(new Float(), _ => new Text.DoubleTypeHandler(), () => new Binary.DoubleTypeHandler());
        Register<decimal>(new Numeric(), _ => new Text.DecimalTypeHandler(), () => new Binary.DecimalTypeHandler());
        Register<DateOnly>(new Date(), style => new Text.DateTypeHandler(style), () => new Binary.DateTypeHandler());
        Register<TimeOnly>(new Time(), style => new Text.TimeTypeHandler(style), () => new Binary.TimeTypeHandler());
        Register<DateTime>(new Timestamp(), style => new Text.TimestampTypeHandler(style), () => new Binary.TimestampTypeHandler());
        Register<DateTimeOffset>(new TimestampTz(), style => new Text.TimestampTzTypeHandler(style), () => new Binary.TimestampTzTypeHandler());
        Register<DateTimeOffset>(new TimeTz(), _ => new Text.TimeTzTypeHandler(), () => new Binary.TimeTzTypeHandler(), defaultForClr: false);
        Register<PgInterval>(new Interval(),
            _ => new Text.ValueHandler<PgInterval>(IntervalCodec.Format, IntervalCodec.Parse),
            () => new Binary.PayloadHandler<PgInterval>(IntervalCodec.Encode, IntervalCodec.Decode, 16));
        defaults.Add(typeof(TimeSpan), new TimeSpanInterval());
        Register<string>(new PgType(25, -1, -1), _ => new Text.ValueHandler<string>(ValidateText, ValidateText),
            () => new Binary.PayloadHandler<string>(s => Utf8.GetBytes(ValidateText(s)),
                bytes => ValidateText(Utf8.GetString(bytes))), defaultForClr: false);

        RegisterGeometry<PgPoint>(600, 16, p => p.Point(), b => GeometryCodec.PointAt(b, 0));
        RegisterGeometry<PgLineSegment>(601, 32, p => p.Segment(),
            b => new PgLineSegment(GeometryCodec.PointAt(b, 0), GeometryCodec.PointAt(b, 16)));
        RegisterGeometry<PgPath>(602, -1, p => p.Path(),
            b => new PgPath(GeometryCodec.DecodePoints(b, true), b[0] == 1));
        RegisterGeometry<PgBox>(603, 32, p => p.Box(),
            b => new PgBox(GeometryCodec.PointAt(b, 0), GeometryCodec.PointAt(b, 16)));
        RegisterGeometry<PgPolygon>(604, -1, p => p.Polygon(),
            b => new PgPolygon(GeometryCodec.DecodePoints(b, false)));
        RegisterGeometry<PgLine>(628, 24, p => p.Line(), GeometryCodec.DecodeLine);
        RegisterGeometry<PgCircle>(718, 24, p => p.Circle(), GeometryCodec.DecodeCircle);

        RegisterRange(3904, 23);
        RegisterMultirange(4451, 3904);
        RegisterRange(3906, 1700);
        RegisterMultirange(4532, 3906);
        RegisterRange(3908, 1114);
        RegisterMultirange(4533, 3908);
        RegisterRange(3910, 1184);
        RegisterMultirange(4534, 3910);
        RegisterRange(3912, 1082);
        RegisterMultirange(4535, 3912);
        RegisterRange(3926, 20);
        RegisterMultirange(4536, 3926);

        RegisterArray(1000, 16);
        RegisterArray(1001, 17);
        RegisterArray(1002, 18);
        RegisterArray(1003, 19);
        RegisterArray(1016, 20);
        RegisterArray(1005, 21);
        RegisterArray(1007, 23);
        RegisterArray(1009, 25);
        RegisterArray(199, 114);
        RegisterArray(143, 142);
        RegisterArray(651, 650);
        RegisterArray(1021, 700);
        RegisterArray(1022, 701);
        RegisterArray(775, 774);
        RegisterArray(1040, 829);
        RegisterArray(1041, 869);
        RegisterArray(1015, 1043);
        RegisterArray(1182, 1082);
        RegisterArray(1183, 1083);
        RegisterArray(1115, 1114);
        RegisterArray(1185, 1184);
        RegisterArray(1187, 1186);
        RegisterArray(1270, 1266);
        RegisterArray(1561, 1560);
        RegisterArray(1563, 1562);
        RegisterArray(1231, 1700);
        RegisterArray(2951, 2950);
        RegisterArray(3807, 3802);
        RegisterArray(1014, 1042);
        RegisterArray(1017, 600);
        RegisterArray(1018, 601);
        RegisterArray(1019, 602);
        RegisterArray(1020, 603, ';');
        RegisterArray(1027, 604);
        RegisterArray(629, 628);
        RegisterArray(719, 718);
        RegisterArray(3905, 3904);
        RegisterArray(3907, 3906);
        RegisterArray(3909, 3908);
        RegisterArray(3911, 3910);
        RegisterArray(3913, 3912);
        RegisterArray(3927, 3926);
        RegisterArray(6150, 4451);
        RegisterArray(6151, 4532);
        RegisterArray(6152, 4533);
        RegisterArray(6153, 4534);
        RegisterArray(6155, 4535);
        RegisterArray(6157, 4536);
    }

    /// <summary>Map CLR enum values to exact PostgreSQL labels in both formats.</summary>
    public PgEnumType<T> RegisterEnum<T>(int oid, IReadOnlyDictionary<T, string> labels,
        bool defaultForClr = true) where T : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(labels);
        var names = labels.ToDictionary(pair => pair.Key, pair => ValidateName(pair.Value ?? throw new ArgumentException("Missing enum label.", nameof(labels))));
        var values = names.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);
        string Format(T value) => names.TryGetValue(value, out var label) ? label
            : throw new InvalidCastException($"Unmapped enum value for OID {oid}.");
        T Parse(string label) => values.TryGetValue(label, out var value) ? value
            : throw new FormatException($"Unknown enum label for OID {oid}.");

        var type = new PgEnumType<T>(oid, names);
        Register<T>(type, _ => new Text.ValueHandler<T>(Format, Parse),
            () => new Binary.PayloadHandler<T>(v => Utf8.GetBytes(Format(v)), b => Parse(Utf8.GetString(b))),
            defaultForClr);
        return type;
    }

    private Mapping LookupNested(int oid)
    {
        var mapping = Lookup(oid);
        // An OID alone gives no character width. Reserve the char default for known character(1).
        return mapping.Type is BpChar
            ? mapping with { Clr = typeof(string), Type = new PgType(oid, -1, -1) }
            : mapping;
    }

    /// <summary>Use an existing mapping under a distinct domain OID, without enforcing SQL constraints.</summary>
    public PgDomainType RegisterDomain(int oid, int baseOid)
    {
        var scalar = LookupNested(baseOid);
        var type = new PgDomainType(oid, scalar.Type);
        int modifier = scalar.Type.TypeModifier;
        var mapping = new Mapping(scalar.Clr, type,
            scalar.Text == null ? null : (style, _) => scalar.Text(style, modifier),
            scalar.Binary == null ? null : _ => scalar.Binary(modifier));
        if (!mappings.TryAdd(oid, mapping))
            throw new ArgumentException($"OID {oid} is already registered.", nameof(oid));
        return type;
    }

    /// <summary>Register ordered field OIDs. All fields must support at least one common format.</summary>
    public PgCompositeType RegisterComposite(int oid, params int[] fieldOids)
    {
        var fields = fieldOids.Select(LookupNested).ToArray();
        var type = new PgCompositeType(oid, fields.Select(f => f.Type).ToArray());
        Register<PgComposite>(type, fields.Any(f => f.Text == null) ? null : style =>
        {
            var codec = new CompositeCodec(type, fields.Select(f => f.Text!(style, f.Type.TypeModifier)).ToArray());
            return new Text.ValueHandler<PgComposite>(codec.Format, codec.Parse);
        }, fields.Any(f => f.Binary == null) ? null : () =>
        {
            var codec = new CompositeCodec(type, fields.Select(f => f.Binary!(f.Type.TypeModifier)).ToArray());
            return new Binary.PayloadHandler<PgComposite>(codec.Encode, codec.Decode);
        }, defaultForClr: false);
        return type;
    }

    /// <summary>Register a range using the formats and modifier of an existing subtype.</summary>
    public PgRangeType RegisterRange(int rangeOid, int subtypeOid)
    {
        var scalar = Lookup(subtypeOid);
        var type = new PgRangeType(rangeOid, scalar.Type);
        Register<PgRange>(type, scalar.Text == null ? null : style =>
        {
            var codec = new Text.RangeCodec(subtypeOid, scalar.Text(style, scalar.Type.TypeModifier));
            return new Text.ValueHandler<PgRange>(codec.Format, codec.Parse);
        }, scalar.Binary == null ? null : () =>
        {
            var codec = new Binary.RangeCodec(subtypeOid, scalar.Binary(scalar.Type.TypeModifier));
            return new Binary.PayloadHandler<PgRange>(codec.Encode, codec.Decode);
        }, defaultForClr: false);
        return type;
    }

    /// <summary>Register a multirange for a previously registered range OID.</summary>
    public PgMultirangeType RegisterMultirange(int multirangeOid, int rangeOid)
    {
        var range = Lookup(rangeOid);
        if (range.Type is not PgRangeType rangeType)
            throw new ArgumentException("Expected a registered range OID.", nameof(rangeOid));
        var type = new PgMultirangeType(multirangeOid, rangeType);
        var subtype = rangeType.Subtype;
        int oid = subtype.DataTypeObjectId;
        var scalar = Lookup(oid);
        Register<PgMultirange>(type, scalar.Text == null ? null : style =>
        {
            var codec = new Text.RangeCodec(oid, scalar.Text(style, subtype.TypeModifier));
            return new Text.ValueHandler<PgMultirange>(codec.FormatMany, codec.ParseMany);
        }, range.Binary == null ? null : () =>
        {
            var codec = new Binary.MultirangeCodec(oid, range.Binary(rangeType.TypeModifier));
            return new Binary.PayloadHandler<PgMultirange>(codec.Encode, codec.Decode);
        }, defaultForClr: false);
        return type;
    }

    /// <summary>Register a comma-delimited array using the formats available for an existing scalar OID.</summary>
    public PgArrayType RegisterArray(int arrayOid, int elementOid)
        => RegisterArray(arrayOid, elementOid, ',');

    private PgArrayType RegisterArray(int arrayOid, int elementOid, char delimiter)
    {
        var scalar = Lookup(elementOid);
        if (scalar.Type is PgArrayType)
            throw new NotSupportedException("Use multiple dimensions for nested arrays.");
        var type = new PgArrayType(arrayOid, scalar.Type);
        var mapping = new Mapping(typeof(PgArray), type,
            scalar.Text is null ? null : (style, modifier) =>
            {
                var codec = new Text.ArrayCodec(elementOid, scalar.Text(style, modifier), delimiter);
                return new Text.ValueHandler<PgArray>(codec.Format, codec.Parse);
            },
            scalar.Binary is null ? null : modifier =>
            {
                var codec = new Binary.ArrayCodec(elementOid, scalar.Binary(modifier));
                return new Binary.PayloadHandler<PgArray>(codec.Encode, codec.Decode);
            });
        if (!mappings.TryAdd(arrayOid, mapping))
            throw new ArgumentException($"OID {arrayOid} is already registered.", nameof(arrayOid));
        return type;
    }

    internal static readonly System.Text.UTF8Encoding Utf8 = new(false, true);

    internal static string ValidateText(string value)
        => !value.Contains('\0') ? value : throw new FormatException("PostgreSQL text cannot contain NUL.");

    private static string ValidateName(string value)
        => !value.Contains('\0') && Utf8.GetByteCount(value) < 64 ? value
            : throw new FormatException("A PostgreSQL name must fit in 63 UTF-8 bytes and contain no NUL.");

    private void RegisterIdentifier(int oid, bool defaultForClr = false)
        => Register<uint>(new PgType(oid, 4, -1),
            _ => new Text.ValueHandler<uint>(value => value.ToString(CultureInfo.InvariantCulture),
                text => text.All(c => c is >= '0' and <= '9')
                    ? uint.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture)
                    : throw new FormatException("Expected a numeric OID. Symbolic identifiers require catalog resolution.")),
            () => new Binary.PayloadHandler<uint>(value =>
            {
                var bytes = new byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
                return bytes;
            }, bytes => BinaryPrimitives.ReadUInt32BigEndian(bytes), 4), defaultForClr);

    private void RegisterGeometry<T>(int oid, short size, Func<GeometryParser, T> parse, Func<byte[], T> decode)
    {
        Register<T>(new PgType(oid, size, -1),
            _ => new Text.ValueHandler<T>(GeometryCodec.Format, text =>
            {
                var parser = new GeometryParser(text);
                var value = parse(parser);
                parser.End();
                return value;
            }),
            () => new Binary.PayloadHandler<T>(GeometryCodec.Encode, decode, size < 0 ? null : size));
    }

    private void RegisterNetwork<T>(int oid, Func<IPAddress, int, T> create) where T : PgNetwork
        => Register<T>(new PgType(oid, -1, -1),
            _ => new Text.ValueHandler<T>(NetworkCodec.Format, s => NetworkCodec.Parse(s, create)),
            () => new Binary.PayloadHandler<T>(NetworkCodec.Encode, bytes => NetworkCodec.Decode(bytes, create)));

    private void RegisterMac<T>(int oid, short size, Func<T, PhysicalAddress> get, Func<PhysicalAddress, T> create)
        => Register<T>(new PgType(oid, size, -1),
            _ => new Text.ValueHandler<T>(v => NetworkCodec.FormatMac(get(v)), s => create(NetworkCodec.ParseMac(s))),
            () => new Binary.PayloadHandler<T>(v => get(v).GetAddressBytes(), bytes => create(new PhysicalAddress(bytes)), size));

    private void RegisterBits<T>(int oid, Func<string, T> create) where T : PgBitString
    {
        var type = new PgType(oid, -1, -1);
        defaults.Add(typeof(T), type);
        mappings.Add(oid, new Mapping(typeof(T), type, (_, modifier) =>
        {
            var codec = new BitCodec<T>(modifier, create);
            return new Text.ValueHandler<T>(codec.Format, codec.Parse);
        }, modifier =>
        {
            var codec = new BitCodec<T>(modifier, create);
            return new Binary.PayloadHandler<T>(codec.Encode, codec.Decode);
        }));
    }

    /// <summary>Register one PostgreSQL type before using the registry.</summary>
    /// <typeparam name="T">The CLR value type.</typeparam>
    /// <param name="type">OID, size and modifier for the field.</param>
    /// <param name="text">Text handler factory or null to reject text.</param>
    /// <param name="binary">Binary handler factory or null to reject binary.</param>
    /// <param name="defaultForClr">Select this mapping when only the CLR type is supplied.</param>
    /// <exception cref="ArgumentException">Both factories are absent or an OID or default is already registered.</exception>
    public void Register<T>(PgType type, Func<IDateStyle, ITypeHandler>? text,
        Func<ITypeHandler>? binary, bool defaultForClr = true)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (text is null && binary is null)
            throw new ArgumentException("At least one handler is required.");
        if (defaultForClr && defaults.ContainsKey(typeof(T)))
            throw new ArgumentException($"A default mapping already exists for {typeof(T)}.");
        var mapping = new Mapping(typeof(T), type,
            text is null ? null : (style, _) => text(style),
            binary is null ? null : _ => binary());
        if (!mappings.TryAdd(type.DataTypeObjectId, mapping))
            throw new ArgumentException($"OID {type.DataTypeObjectId} is already registered.", nameof(type));
        if (defaultForClr)
            defaults.Add(typeof(T), type);
    }

    public PgType GetDefault(Type type)
        => defaults.TryGetValue(type, out var value) ? value
            : throw new InvalidCastException($"No default PostgreSQL type for {type}.");

    private Mapping Lookup(int oid)
        => mappings.TryGetValue(oid, out var mapping) ? mapping
            : throw new KeyNotFoundException($"Unknown PostgreSQL OID {oid}.");

    public PgType GetTypeByOid(int oid) => Lookup(oid).Type;

    internal PgType ReadMetadata(int oid, short size, int modifier)
    {
        var type = GetTypeByOid(oid);
        if (type is PgArrayType array && size == -1 && modifier != type.TypeModifier)
            return new PgArrayType(oid, array.ElementType, modifier);
        return type.TypeModifier == modifier && type.DataTypeSize == size
            ? type : new PgType(oid, size, modifier);
    }

    internal ITypeHandler Resolve(PgType type, EncodingFormat format, IDateStyle style)
    {
        // A locally declared TimeSpan requests a checked conversion from the wire interval.
        if (type is TimeSpanInterval)
            return format switch
            {
                EncodingFormat.Text => new Text.ValueHandler<TimeSpan>(
                    v => IntervalCodec.Format(PgInterval.FromTimeSpan(v)), s => IntervalCodec.Parse(s).ToTimeSpan()),
                EncodingFormat.Binary => new Binary.IntervalTypeHandler(),
                _ => throw new NotSupportedException()
            };

        var oid = type.DataTypeObjectId;
        var modifier = type.TypeModifier;
        var mapping = Lookup(oid);
        return format switch
        {
            EncodingFormat.Text when mapping.Text != null => mapping.Text(style, modifier),
            EncodingFormat.Binary when mapping.Binary != null => mapping.Binary(modifier),
            _ => throw new NotSupportedException($"OID {oid} does not support format {format}.")
        };
    }
}

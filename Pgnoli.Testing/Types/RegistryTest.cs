using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.PgTypes;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types;

public class RegistryTest
{
    [Test]
    public void CustomMappingsKeepTheirIdentity()
    {
        var registry = new PgTypeRegistry();
        var labels = new Dictionary<DayOfWeek, string> { [DayOfWeek.Monday] = "mon" };
        var day = registry.RegisterEnum(51000, labels);
        labels.Clear();
        Assert.That(day.Labels[DayOfWeek.Monday], Is.EqualTo("mon"));
        var domain = registry.RegisterDomain(51001, 51000);
        var pair = registry.RegisterComposite(51002, 51001, 23);
        Assert.That(registry.GetDefault(typeof(DayOfWeek)), Is.SameAs(day));
        Assert.That(domain.BaseType, Is.SameAs(day));
        Assert.That(domain.DataTypeSize, Is.EqualTo(4));
        Assert.That(pair.Fields[0], Is.SameAs(domain));
        Assert.Throws<KeyNotFoundException>(() => registry.RegisterDomain(51003, 99999));
        Assert.Throws<KeyNotFoundException>(() => registry.RegisterComposite(51003, 99999));
        Assert.Throws<ArgumentException>(() => registry.RegisterDomain(51002, 23));
        Assert.Throws<ArgumentException>(() => registry.RegisterEnum(51003,
            new Dictionary<DayOfWeek, string> { [DayOfWeek.Monday] = "x", [DayOfWeek.Sunday] = "x" }));
    }

    [TestCase(typeof(char), 1042, -1)]
    [TestCase(typeof(uint), 26, 4)]
    [TestCase(typeof(PgMoney), 790, 8)]
    [TestCase(typeof(Guid), 2950, 16)]
    [TestCase(typeof(decimal), 1700, -1)]
    [TestCase(typeof(string), 1043, -1)]
    [TestCase(typeof(byte[]), 17, -1)]
    [TestCase(typeof(PgJson), 114, -1)]
    [TestCase(typeof(PgJsonb), 3802, -1)]
    [TestCase(typeof(PgTsVector), 3614, -1)]
    [TestCase(typeof(PgTsQuery), 3615, -1)]
    [TestCase(typeof(PgJsonPath), 4072, -1)]
    [TestCase(typeof(PgXml), 142, -1)]
    [TestCase(typeof(PgBit), 1560, -1)]
    [TestCase(typeof(PgVarbit), 1562, -1)]
    [TestCase(typeof(PgInet), 869, -1)]
    [TestCase(typeof(PgCidr), 650, -1)]
    [TestCase(typeof(PgMacaddr), 829, 6)]
    [TestCase(typeof(PgMacaddr8), 774, 8)]
    [TestCase(typeof(PgInterval), 1186, 16)]
    [TestCase(typeof(TimeSpan), 1186, 16)]
    [TestCase(typeof(DateTimeOffset), 1184, 8)]
    public void ClrDefaultsSelectFieldMetadata(Type clr, int oid, int size)
    {
        var registry = new PgTypeRegistry();
        var factory = new TypeHandlerFactory(new IsoYMD(), registry);
        foreach (var format in Enum.GetValues<EncodingFormat>())
        {
            var field = RowDescription.Using(registry).With(clr, "v", format).Build().Payload.Fields.Single();
            Assert.That(field.PgType.DataTypeObjectId, Is.EqualTo(oid));
            Assert.That(field.PgType.DataTypeSize, Is.EqualTo(size));
            Assert.That(factory.Instantiate(field), Is.Not.Null);
        }
    }

    [TestCase(790, 8, -1)]
    [TestCase(26, 4, -1)]
    [TestCase(24, 4, -1)]
    [TestCase(2202, 4, -1)]
    [TestCase(2203, 4, -1)]
    [TestCase(2204, 4, -1)]
    [TestCase(2205, 4, -1)]
    [TestCase(2206, 4, -1)]
    [TestCase(3734, 4, -1)]
    [TestCase(3769, 4, -1)]
    [TestCase(4089, 4, -1)]
    [TestCase(4096, 4, -1)]
    [TestCase(4191, 4, -1)]
    [TestCase(18, 1, -1)]
    [TestCase(1042, -1, 5)]
    [TestCase(1043, -1, -1)]
    [TestCase(1184, 8, -1)]
    [TestCase(1266, 12, -1)]
    [TestCase(3614, -1, -1)]
    [TestCase(3615, -1, -1)]
    [TestCase(4072, -1, -1)]
    [TestCase(2950, 16, -1)]
    public void BuiltInMetadataAndUnsupportedFormat(int oid, short size, int modifier)
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        var type = factory.Registry.GetTypeByOid(oid);
        Assert.That(factory.Registry.ReadMetadata(oid, size, modifier), Is.SameAs(type));
        var field = new FieldDescription("v", 0, 0, type, (EncodingFormat)2);
        Assert.Throws<NotSupportedException>(() => factory.Instantiate(field));
    }

    [TestCase(1266, "TimeTzTypeHandler")]
    [TestCase(1184, "TimestampTzTypeHandler")]
    public void ExplicitOidWinsOverClrDefault(int oid, string handlerName)
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        foreach (var format in Enum.GetValues<EncodingFormat>())
        {
            var field = oid == 1266 ? FieldDescription.TimeTz("t", format) : FieldDescription.TimestampTz("t", format);
            Assert.That(field.PgType.DataTypeObjectId, Is.EqualTo(oid));
            Assert.That(factory.Instantiate(field).GetType().Name, Is.EqualTo(handlerName));
            field.PgType = factory.Registry.ReadMetadata(oid, field.PgType.DataTypeSize, 3);
            Assert.That(field.PgType.TypeModifier, Is.EqualTo(3));
            Assert.That(factory.Instantiate(field).GetType().Name, Is.EqualTo(handlerName));
        }
    }

    [Test]
    public void EveryBuiltInSupportsItsAdvertisedFormats()
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        foreach (var oid in new[] { 16, 18, 20, 21, 23, 25, 700, 701, 1042, 1043, 1082, 1083, 1114, 1184, 1186, 1266, 1700, 2950, 17, 19, 114, 142, 3802, 4072, 3614, 3615, 1560, 1562, 650, 774, 829, 869,
            790, 26, 24, 2202, 2203, 2204, 2205, 2206, 3734, 3769, 4089, 4096, 4191,
            600, 601, 602, 603, 604, 628, 718,
            3904, 4451, 3906, 4532, 3908, 4533, 3910, 4534, 3912, 4535, 3926, 4536,
            1000, 1001, 1002, 1003, 1016, 1005, 1007, 1009, 199, 143, 651, 1021, 1022, 775,
            1040, 1041, 1015, 1182, 1183, 1115, 1185, 1187, 1270, 1561, 1563, 1231, 2951, 3807,
            1014, 1017, 1018, 1019, 1020, 1027, 629, 719,
            3905, 3907, 3909, 3911, 3913, 3927, 6150, 6151, 6152, 6153, 6155, 6157 })
        {
            var field = new FieldDescription("x", 0, 0, factory.Registry.GetTypeByOid(oid), EncodingFormat.Binary);
            Assert.That(factory.Instantiate(field), Is.Not.Null);
            field.FormatCode = EncodingFormat.Text;
            Assert.That(factory.Instantiate(field), Is.Not.Null);
        }
    }

    [TestCase(1014, 1042)]
    [TestCase(1017, 600)]
    [TestCase(1018, 601)]
    [TestCase(1019, 602)]
    [TestCase(1020, 603)]
    [TestCase(1027, 604)]
    [TestCase(629, 628)]
    [TestCase(719, 718)]
    [TestCase(3905, 3904)]
    [TestCase(3907, 3906)]
    [TestCase(3909, 3908)]
    [TestCase(3911, 3910)]
    [TestCase(3913, 3912)]
    [TestCase(3927, 3926)]
    [TestCase(6150, 4451)]
    [TestCase(6151, 4532)]
    [TestCase(6152, 4533)]
    [TestCase(6153, 4534)]
    [TestCase(6155, 4535)]
    [TestCase(6157, 4536)]
    public void ArrayElementMapping(int arrayOid, int elementOid)
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        var type = (PgArrayType)factory.Registry.GetTypeByOid(arrayOid);
        Assert.That(type.ElementType, Is.SameAs(factory.Registry.GetTypeByOid(elementOid)));
        foreach (var format in Enum.GetValues<EncodingFormat>())
        {
            var handler = factory.Instantiate(new FieldDescription("items", 0, 0, type, format));
            var buffer = new Buffer(new byte[32]);
            handler.Write(new PgArray(elementOid, Array.Empty<int>(), Array.Empty<object>()), ref buffer);
            buffer.Reset();
            Assert.That(((PgArray)handler.Read(ref buffer)).ElementOid, Is.EqualTo(elementOid));
        }
    }

    [Test]
    public void CustomRangesInheritSubtypeFormats()
    {
        var registry = new PgTypeRegistry();
        Assert.Throws<InvalidCastException>(() => registry.GetDefault(typeof(PgRange)));
        Assert.Throws<InvalidCastException>(() => registry.GetDefault(typeof(PgMultirange)));
        Assert.Throws<KeyNotFoundException>(() => registry.RegisterRange(50001, 50000));
        Assert.Throws<ArgumentException>(() => registry.RegisterMultirange(50002, 23));
        registry.Register<Code>(new PgType(50000, 4, -1), null, () => new CodeHandler());
        var range = registry.RegisterRange(50001, 50000);
        var multi = registry.RegisterMultirange(50002, 50001);
        Assert.That(multi.RangeType.Subtype, Is.SameAs(registry.GetTypeByOid(50000)));
        Assert.Throws<ArgumentException>(() => registry.RegisterRange(50001, 23));
        var factory = new TypeHandlerFactory(new IsoYMD(), registry);
        var field = new FieldDescription("codes", 0, 0, multi, EncodingFormat.Text);
        Assert.Throws<NotSupportedException>(() => factory.Instantiate(field));
        field.FormatCode = EncodingFormat.Binary;
        var rows = new DataRowSerializer(new[] { field }, factory);
        var value = new PgMultirange(50000, new[] { new PgRange(50000, null, new Code(42)) });
        Assert.That(rows.Read(rows.Build(value).GetBytes()).Payload.Values.Single(), Is.EqualTo(value));
        Assert.Throws<InvalidCastException>(() => rows.Build(new PgMultirange(23, Array.Empty<PgRange>())));
    }

    [Test]
    public void ArrayRegistrationUsesExistingScalarFormats()
    {
        var registry = new PgTypeRegistry();
        Assert.Throws<InvalidCastException>(() => registry.GetDefault(typeof(PgArray)));
        Assert.Throws<KeyNotFoundException>(() => registry.RegisterArray(50001, 50000));
        Assert.Throws<NotSupportedException>(() => registry.RegisterArray(50001, 1007));
        Assert.Throws<ArgumentException>(() => registry.RegisterArray(1007, 25));
        registry.Register<Code>(new PgType(50000, 4, -1), null, () => new CodeHandler());
        var type = registry.RegisterArray(50001, 50000);
        Assert.That(type.ElementType, Is.SameAs(registry.GetTypeByOid(50000)));
        Assert.That(type.DataTypeSize, Is.EqualTo(-1));
        Assert.That(type.TypeModifier, Is.EqualTo(-1));
        var factory = new TypeHandlerFactory(new IsoYMD(), registry);
        var field = new FieldDescription("codes", 0, 0, type, EncodingFormat.Text);
        Assert.Throws<NotSupportedException>(() => factory.Instantiate(field));
        field.FormatCode = EncodingFormat.Binary;
        var rows = new DataRowSerializer(new[] { field }, factory);
        var values = new object?[] { null, new Code(42) };
        var bytes = rows.Build(new PgArray(50000, new[] { 2 }, values)).GetBytes();
        Assert.That(((PgArray)rows.Read(bytes).Payload.Values.Single()!).Values, Is.EqualTo(values));
    }

    private record struct Code(int Value);
    private sealed class CodeHandler : ITypeHandler
    {
        public void Write(object value, ref Buffer buffer)
        {
            buffer.WriteInt(4);
            buffer.WriteInt(((Code)value).Value);
        }

        public object Read(ref Buffer buffer)
        {
            Assert.That(buffer.ReadInt(), Is.EqualTo(4));
            return new Code(buffer.ReadInt());
        }
    }

    [Test]
    public void CustomRegistrationWorksForMetadataAndRows()
    {
        var registry = new PgTypeRegistry();
        var type = new PgType(50000, 4, -1);
        registry.Register<Code>(type, null, () => new CodeHandler());
        var factory = new TypeHandlerFactory(new IsoYMD(), registry);
        var schema = RowDescription.Using(registry).With<Code>("code", EncodingFormat.Binary).Build();
        var fields = schema.Payload.Fields.ToArray();
        var row = new DataRow.DataRowBuilder(fields, factory).With(new Code(42)).Build();
        var decoded = new DataRow(row.GetBytes(), fields, factory);
        decoded.Read();
        Assert.That(decoded.Payload.Values.Single(), Is.EqualTo(new Code(42)));
        Assert.Throws<ArgumentException>(() => registry.Register<Code>(type, null, () => new CodeHandler(), false));
        Assert.Throws<KeyNotFoundException>(() => registry.GetTypeByOid(-10));
        Assert.That(registry.ReadMetadata(1043, -1, 44).TypeModifier, Is.EqualTo(44));
    }
}

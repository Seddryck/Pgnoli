using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.PgTypes;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types;

public class RegistryTest
{
    [TestCase(typeof(Guid), 2950, 16)]
    [TestCase(typeof(decimal), 1700, -1)]
    [TestCase(typeof(string), 1043, -1)]
    [TestCase(typeof(byte[]), 17, -1)]
    [TestCase(typeof(PgJson), 114, -1)]
    [TestCase(typeof(PgJsonb), 3802, -1)]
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

    [TestCase(1266, "TimeTzTypeHandler")]
    [TestCase(1184, "TimestampTzTypeHandler")]
    public void ExplicitOidWinsOverClrDefault(int oid, string handlerName)
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        foreach (var format in Enum.GetValues<EncodingFormat>())
        {
            var field = new FieldDescription("t", 0, 0, factory.Registry.GetTypeByOid(oid), format);
            Assert.That(factory.Instantiate(field).GetType().Name, Is.EqualTo(handlerName));
        }
    }

    [Test]
    public void EveryBuiltInSupportsItsAdvertisedFormats()
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        foreach (var oid in new[] { 16, 18, 20, 21, 23, 25, 700, 701, 1043, 1082, 1083, 1114, 1184, 1186, 1266, 1700, 2950, 17, 19, 114, 142, 3802, 1560, 1562, 650, 774, 829, 869 })
        {
            var field = new FieldDescription("x", 0, 0, factory.Registry.GetTypeByOid(oid), EncodingFormat.Binary);
            Assert.That(factory.Instantiate(field), Is.Not.Null);
            field.FormatCode = EncodingFormat.Text;
            Assert.That(factory.Instantiate(field), Is.Not.Null);
        }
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

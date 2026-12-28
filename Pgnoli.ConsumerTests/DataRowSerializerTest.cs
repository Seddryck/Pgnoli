using NUnit.Framework;
using System.Net;
using System.Net.NetworkInformation;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
// sample:type-imports
using Pgnoli.Types;
// end-sample
using Pgnoli.Types.PgTypes;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.ConsumerTests;

public class DataRowSerializerTest
{
    [Test]
    public void FullTextFieldsKeepFollowingColumnAligned()
    {
        // sample:full-text-fields
        var factory = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));
        var schema = RowDescription.Using(factory.Registry)
            .With<PgTsVector>("document", EncodingFormat.Text)
            .With<PgTsQuery>("query", EncodingFormat.Binary)
            .With<int>("id", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, factory);
        var document = new PgTsVector(new PgTsLexeme("a", new PgTsPosition(1, 'A')));
        var query = new PgTsQuery(new PgTsQuery.Term("a", PgTsWeights.A, true));
        var row = rows.Build(document, query, 42);
        // end-sample
        var expected = Convert.FromHexString("44000000250003000000062761273A314100000009000000010108016100000000040000002A");
        Assert.That(row.GetBytes(), Is.EqualTo(expected));
        var values = rows.Read(expected).Payload.Values;
        Assert.That(((PgTsVector)values[0]!).Lexemes.Single().Positions.Single(), Is.EqualTo(new PgTsPosition(1, 'A')));
        Assert.That(values[1], Is.EqualTo(query));
        Assert.That(values[2], Is.EqualTo(42));
        var next = rows.Read(rows.Build(new PgTsVector(), null, 43).GetBytes()).Payload.Values;
        Assert.That(((PgTsVector)next[0]!).Lexemes, Is.Empty);
        Assert.That(next[1], Is.Null);
        Assert.That(next[2], Is.EqualTo(43));
    }

    [Test]
    public void CustomFieldsKeepFollowingColumnAligned()
    {
        // sample:custom-fields
        var registry = new PgTypeRegistry();
        registry.RegisterEnum(51010, new Dictionary<DayOfWeek, string> { [DayOfWeek.Monday] = "mon" });
        var day = registry.RegisterDomain(51011, 51010);
        var slot = registry.RegisterComposite(51012, 51011, 25);
        var factory = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"), registry);
        var schema = RowDescription.Using(registry)
            .With(new FieldDescription("slot", 0, 0, slot, EncodingFormat.Text))
            .With(new FieldDescription("day", 0, 0, day, EncodingFormat.Binary))
            .With<int>("id", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, factory);
        var row = rows.Build(new PgComposite(51012, DayOfWeek.Monday, ""), DayOfWeek.Monday, 42);
        // end-sample
        var expected = Convert.FromHexString("4400000021000300000008286D6F6E2C222229000000036D6F6E000000040000002A");
        Assert.That(row.GetBytes(), Is.EqualTo(expected));
        var values = rows.Read(expected).Payload.Values;
        Assert.That(((PgComposite)values[0]!).Values, Is.EqualTo(new object[] { DayOfWeek.Monday, "" }));
        Assert.That(values[1], Is.EqualTo(DayOfWeek.Monday));
        Assert.That(values[2], Is.EqualTo(42));
        Assert.That(rows.Read(rows.Build(null, null, 43).GetBytes()).Payload.Values,
            Is.EqualTo(new object?[] { null, null, 43 }));
    }

    [Test]
    public void MoneyAndIdentifiersKeepFollowingColumnAligned()
    {
        // sample:money-identifiers
        var factory = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));
        var schema = RowDescription.Using(factory.Registry)
            .With<PgMoney>("price", EncodingFormat.Text)
            .With<uint>("id", EncodingFormat.Binary)
            .With(new FieldDescription("relation", 0, 0, factory.Registry.GetTypeByOid(2205), EncodingFormat.Text))
            .With<int>("quantity", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, factory);
        var row = rows.Build(new PgMoney(123), uint.MaxValue, 42u, 3);
        // end-sample
        var expected = Convert.FromHexString("440000002500040000000524312E323300000004FFFFFFFF0000000234320000000400000003");
        Assert.That(row.GetBytes(), Is.EqualTo(expected));
        Assert.That(rows.Read(expected).Payload.Values, Is.EqualTo(new object[] { new PgMoney(123), uint.MaxValue, 42u, 3 }));
        var next = rows.Build(null, null, null, 4);
        Assert.That(rows.Read(next.GetBytes()).Payload.Values, Is.EqualTo(new object?[] { null, null, null, 4 }));
    }

    [TestCase(EncodingFormat.Text, "440000001C000300000002C3A9000000045C333531000000040000002A")]
    [TestCase(EncodingFormat.Binary, "4400000019000300000002C3A900000001E9000000040000002A")]
    public void CharacterFieldsKeepDistinctEncodings(EncodingFormat format, string hex)
    {
        var factory = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));
        var character = FieldDescription.BpChar("c", format);
        Assert.That(character.PgType.DataTypeObjectId, Is.EqualTo(1042));
        Assert.That(character.PgType.TypeModifier, Is.EqualTo(5));
        var schema = RowDescription.Message.With(character)
            .With(new FieldDescription("internal", 0, 0, factory.Registry.GetTypeByOid(18), format))
            .With<int>("id", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, factory);
        var expected = Convert.FromHexString(hex);
        Assert.That(rows.Build('é', 'é', 42).GetBytes(), Is.EqualTo(expected));
        Assert.That(rows.Read(expected).Payload.Values, Is.EqualTo(new object[] { 'é', 'é', 42 }));
        Assert.Throws<FormatException>(() => rows.Build('\0', 'x', 43));
        var next = rows.Build(null, '\0', 43).GetBytes();
        Assert.That(rows.Read(next).Payload.Values, Is.EqualTo(new object?[] { null, '\0', 43 }));
    }

    [TestCase(EncodingFormat.Text, 1007, "440000001A0002000000087B372C4E554C4C7D000000040000002A")]
    [TestCase(EncodingFormat.Binary, 1007, "440000003200020000002000000001000000010000001700000002000000010000000400000007FFFFFFFF000000040000002A")]
    [TestCase(EncodingFormat.Text, 6150, "440000001D00020000000B7B227B7D222C4E554C4C7D000000040000002A")]
    [TestCase(EncodingFormat.Binary, 6150, "440000003200020000002000000001000000010000116300000002000000010000000400000000FFFFFFFF000000040000002A")]
    public void ArraysKeepNullsAndFollowingColumnAligned(EncodingFormat format, int oid, string hex)
    {
        var factory = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));
        var type = (PgArrayType)factory.Registry.GetTypeByOid(oid);
        var schema = RowDescription.Message
            .With(new FieldDescription("items", 0, 0, type, format))
            .With<int>("id", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, factory);
        object item = oid == 1007 ? 7 : new PgMultirange(23, Array.Empty<PgRange>());
        var items = new PgArray(type.ElementType.DataTypeObjectId, new[] { 2 }, new object?[] { item, null });
        var expected = Convert.FromHexString(hex);
        Assert.That(rows.Build(items, 42).GetBytes(), Is.EqualTo(expected));
        var decoded = rows.Read(expected).Payload.Values;
        Assert.That(((PgArray)decoded[0]!).Values, Is.EqualTo(items.Values));
        Assert.That(decoded[1], Is.EqualTo(42));

        var empty = new PgArray(items.ElementOid, Array.Empty<int>(), Array.Empty<object>());
        var next = rows.Read(rows.Build(empty, 43).GetBytes()).Payload.Values;
        Assert.That(((PgArray)next[0]!).Values, Is.Empty);
        Assert.That(next[1], Is.EqualTo(43));
        Assert.That(rows.Read(rows.Build(null, 44).GetBytes()).Payload.Values, Is.EqualTo(new object?[] { null, 44 }));
    }

    [Test]
    public void MixedFormatsUseOneOrderedSchema()
    {
        // sample:mixed-formats
        var style = new DateStyleFactory().Instantiate("ISO, YMD");
        var handlers = new TypeHandlerFactory(style);
        var schema = RowDescription.Message
            .With<int>("id", EncodingFormat.Binary)
            .With<string>("label", EncodingFormat.Text)
            .With<string>("note", EncodingFormat.Text).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
        var wire = rows.Build(42, "", null).GetBytes();
        var values = rows.Read(wire).Payload.Values;
        Console.WriteLine(Convert.ToHexString(wire));
        Console.WriteLine($"{values[0]} / '{values[1]}' / {values[2] ?? "NULL"}");
        // end-sample

        var expected = Convert.FromHexString("44000000160003000000040000002A00000000FFFFFFFF");
        Assert.That(wire, Is.EqualTo(expected));
        Assert.That(rows.Read(expected).Payload.Values, Is.EqualTo(new object?[] { 42, "", null }));
    }

    [Test]
    public void BinaryRowKeepsUuidOrderJsonbVersionAndCalendarMonths()
    {
        // sample:binary-fields
        var handlers = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));
        var schema = RowDescription.Message
            .With<Guid>("id", EncodingFormat.Binary)
            .With<PgJsonb>("attributes", EncodingFormat.Binary)
            .With<PgInterval>("period", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
        var id = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var wire = rows.Build(id, new PgJsonb("{}"), new PgInterval(2, 1, -1)).GetBytes();
        var values = rows.Read(wire).Payload.Values;
        Console.WriteLine(Convert.ToHexString(wire));
        Console.WriteLine(((PgInterval)values[2]!).Months);
        // end-sample

        var expected = Convert.FromHexString("44000000350003"
            + "0000001000112233445566778899AABBCCDDEEFF"
            + "00000003017B7D"
            + "00000010FFFFFFFFFFFFFFFF0000000100000002");
        Assert.That(wire, Is.EqualTo(expected));
        Assert.That(rows.Read(expected).Payload.Values, Is.EqualTo(new object[] {
            id, new PgJsonb("{}"), new PgInterval(2, 1, -1) }));
    }

    private static TypeHandlerFactory Settings(string style = "ISO, YMD")
        => new(new DateStyleFactory().Instantiate(style));

    private static void CheckRows(EncodingFormat format, params (int Oid, object Value)[] cases)
    {
        var settings = Settings();
        var fields = cases.Select(c => new FieldDescription("v", 0, 0, settings.Registry.GetTypeByOid(c.Oid), format))
            .Append(FieldDescription.Int("tail", EncodingFormat.Binary));
        var rows = new DataRowSerializer(fields, settings);
        foreach (var missing in new[] { false, true, false })
        {
            var values = cases.Select(c => missing ? null : c.Value).Append(42).ToArray();
            Assert.That(rows.Read(rows.Build(values).GetBytes()).Payload.Values, Is.EqualTo(values));
        }
    }

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void GeometryRows(EncodingFormat format)
    {
        var p = new PgPoint(1, -2);
        var q = new PgPoint(0, 3);
        CheckRows(format,
            (600, new PgPoint(1, -2)),
            (601, new PgLineSegment(p, q)),
            (602, new PgPath(new[] { p, q }, false)),
            (603, new PgBox(new PgPoint(1, 3), new PgPoint(0, -2))),
            (604, new PgPolygon(new[] { p, q, new PgPoint(1, 3) })),
            (628, new PgLine(1, -2, 3)),
            (718, new PgCircle(p, 3)));
    }

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void RangeRows(EncodingFormat format)
        => CheckRows(format, (3904, PgRange.Empty(23)), (3904, new PgRange(23, null, null)),
            (4451, new PgMultirange(23, Array.Empty<PgRange>())),
            (4451, new PgMultirange(23, new[] { new PgRange(23, 1, 4), new PgRange(23, 7, null) })));

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void UuidRows(EncodingFormat format) => CheckRows(format, (2950, Guid.NewGuid()));

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void NumericRows(EncodingFormat format)
        => CheckRows(format, (1700, 0.0001m), (1700, 1.23456m), (1700, -123.45678m),
            (1700, decimal.MaxValue), (1700, decimal.MinValue), (1700, 1e-28m));

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void StringRows(EncodingFormat format)
        => CheckRows(format, (25, ""), (19, "café"), (17, Array.Empty<byte>()), (17, new byte[] { 0, 255 }));

    [TestCase(EncodingFormat.Text, "440000001300020000000124000000040000002A")]
    [TestCase(EncodingFormat.Binary, "44000000140002000000020124000000040000002A")]
    public void JsonPathRows(EncodingFormat format, string hex)
    {
        var schema = RowDescription.Message.With<PgJsonPath>("path", format)
            .With<int>("id", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, Settings());
        var root = new PgJsonPath("$");
        var expected = Convert.FromHexString(hex);
        Assert.That(rows.Build(root, 42).GetBytes(), Is.EqualTo(expected));
        Assert.That(rows.Read(expected).Payload.Values, Is.EqualTo(new object[] { root, 42 }));
        var missing = rows.Build(null, 43).GetBytes();
        Assert.That(rows.Read(missing).Payload.Values, Is.EqualTo(new object?[] { null, 43 }));
    }

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void DocumentRows(EncodingFormat format)
        => CheckRows(format, (114, new PgJson("null")), (3802, new PgJsonb("[]")), (142, new PgXml("<é/>")));

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void BitRows(EncodingFormat format)
        => CheckRows(format, (1560, new PgBit("01101")), (1562, new PgVarbit("")));

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void NetworkRows(EncodingFormat format)
        => CheckRows(format, (869, new PgInet(IPAddress.Loopback)), (650, new PgCidr(IPAddress.IPv6Any, 0)),
            (829, new PgMacaddr(PhysicalAddress.Parse("001122334455"))),
            (774, new PgMacaddr8(PhysicalAddress.Parse("0011223344556677"))));

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void TemporalRows(EncodingFormat format)
    {
        CheckRows(format, (1186, new PgInterval(-2, 1, 15)),
            (1266, new DateTimeOffset(2000, 1, 1, 12, 0, 0, TimeSpan.FromHours(5))));
        var rows = new DataRowSerializer(new[] { FieldDescription.Interval("span", format) }, Settings());
        var span = TimeSpan.FromHours(-27);
        Assert.That(rows.Read(rows.Build(span).GetBytes()).Payload.Values[0], Is.EqualTo(span));
        var settings = Settings();
        var intervals = new DataRowSerializer(new[] {
            new FieldDescription("i", 0, 0, settings.Registry.GetTypeByOid(1186), format) }, settings);
        Assert.Throws<InvalidCastException>(() => rows.Read(intervals.Build(new PgInterval(1, 0, 0)).GetBytes()));
    }

    [TestCase("ISO")]
    [TestCase("German")]
    public void TimeWithOffsetHasNoDateStyleDependency(string style)
    {
        var rows = new DataRowSerializer(new[] { FieldDescription.TimeTz("t", EncodingFormat.Text) }, Settings(style));
        var bytes = Convert.FromHexString("440000001500010000000B31323A30303A30302B3035");
        var value = (DateTimeOffset)rows.Read(bytes).Payload.Values[0]!;
        Assert.That(value.Offset, Is.EqualTo(TimeSpan.FromHours(5)));
        Assert.That(value.Hour, Is.EqualTo(12));
    }

    [Test]
    public void ReusesOneHandlerPerColumnForBothDirections()
    {
        var count = 0;
        var registry = new PgTypeRegistry();
        var type = new PgType(51000, 4, -1);
        registry.Register<int>(type, null, () =>
        {
            count++;
            return Settings().Instantiate(FieldDescription.Int("n", EncodingFormat.Binary));
        }, defaultForClr: false);
        var field = new FieldDescription("n", 0, 0, type, EncodingFormat.Binary);
        var fields = new[] { field, field };
        var settings = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO"), registry);
        var rows = new DataRowSerializer(fields, settings);
        fields[0] = FieldDescription.Varchar("s", EncodingFormat.Text);
        for (var i = 0; i < 10; i++)
        {
            var row = rows.Build(i, i + 1);
            Assert.That(rows.Read(row.GetBytes()).Payload.Values, Is.EqualTo(new[] { i, i + 1 }));
        }
        Assert.That(count, Is.EqualTo(2));
        var changed = new DataRowSerializer(fields, settings);
        Assert.That(changed.Build("value", 3).Payload.Values[0], Is.EqualTo("value"));
        Assert.That(count, Is.EqualTo(3));
    }

    [Test]
    public void MixedRowDistinguishesNullAndEmptyAndPreservesFollowingValues()
    {
        var rows = new DataRowSerializer(new[] {
            FieldDescription.Int("missing", EncodingFormat.Binary),
            FieldDescription.Varchar("empty", EncodingFormat.Text),
            FieldDescription.Varchar("label", EncodingFormat.Text),
            FieldDescription.Int("n", EncodingFormat.Binary)
        }, Settings());
        var bytes = Convert.FromHexString("440000001C0004FFFFFFFF0000000000000002C3A9000000040000002A");
        Assert.That(rows.Build(null, "", "é", 42).GetBytes(), Is.EqualTo(bytes));
        Assert.That(rows.Read(bytes).Payload.Values, Is.EqualTo(new object?[] { null, "", "é", 42 }));
    }

    [Test]
    public void RejectsMismatchedCounts()
    {
        var rows = new DataRowSerializer(new[] { FieldDescription.Int("n", EncodingFormat.Binary) }, Settings());
        Assert.Throws<ArgumentException>(() => rows.Build());
        Assert.Throws<ArgumentException>(() => rows.Build(1, 2));
        Assert.Throws<ArgumentException>(() => rows.Read(Convert.FromHexString("44000000060000")));
    }

    [Test]
    public void SeparateSerializersKeepTheirSettings()
    {
        var fields = new[] { FieldDescription.Date("day", EncodingFormat.Text) };
        var iso = new DataRowSerializer(fields, Settings());
        var german = new DataRowSerializer(fields, Settings("German"));
        var date = new DateOnly(2024, 1, 2);
        var first = iso.Build(date).GetBytes();
        Assert.That(german.Build(date).GetBytes(), Is.Not.EqualTo(first));
        Assert.That(iso.Build(date).GetBytes(), Is.EqualTo(first));
    }
}

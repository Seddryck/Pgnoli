using System.Buffers.Binary;
using System.Text;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types.TypeHandlers;

public class ArrayTypeHandlerTest
{
    private static ITypeHandler Handler(int oid, EncodingFormat format, int modifier = -1)
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        return factory.Instantiate(new FieldDescription("a", 0, 0, factory.Registry.ReadMetadata(oid, -1, modifier), format));
    }

    private static Buffer Field(byte[] payload)
    {
        var bytes = new byte[payload.Length + 5];
        BinaryPrimitives.WriteInt32BigEndian(bytes, payload.Length);
        payload.CopyTo(bytes, 4);
        bytes[^1] = 42;
        return new Buffer(bytes);
    }

    private static void Verify(ITypeHandler handler, PgArray array, byte[] payload)
    {
        var reference = Field(payload);
        var output = new Buffer(new byte[payload.Length + 4]);
        handler.Write(array, ref output);
        Assert.That(output.GetBytes(), Is.EqualTo(reference.GetBytes()[..^1]));

        var actual = (PgArray)handler.Read(ref reference);
        Assert.That(actual.ElementOid, Is.EqualTo(array.ElementOid));
        Assert.That(actual.Dimensions, Is.EqualTo(array.Dimensions));
        Assert.That(actual.LowerBounds, Is.EqualTo(array.LowerBounds));
        Assert.That(actual.Values, Is.EqualTo(array.Values));
        Assert.That(reference.ReadByte(), Is.EqualTo(42));
    }

    [Test]
    public void MatrixWithNullAndExplicitBounds()
    {
        var array = new PgArray(23, new[] { 2, 2 }, new object?[] { 1, null, -2, 3 }, new[] { -1, 1 });
        Verify(Handler(1007, EncodingFormat.Binary), array, Convert.FromHexString(
            "000000020000000100000017" + "00000002FFFFFFFF0000000200000001" +
            "0000000400000001FFFFFFFF00000004FFFFFFFE0000000400000003"));
        Verify(Handler(1007, EncodingFormat.Text), array, Encoding.UTF8.GetBytes("[-1:0][1:2]={{1,NULL},{-2,3}}"));
    }

    [Test]
    public void CharacterWidthSelectsElementHandler()
    {
        var single = new PgArray(1042, new[] { 1 }, new object[] { 'é' });
        Verify(Handler(1014, EncodingFormat.Text, 5), single, Encoding.UTF8.GetBytes("{é}"));
        Verify(Handler(1014, EncodingFormat.Binary, 5), single,
            Convert.FromHexString("000000010000000000000412000000010000000100000002C3A9"));

        var wide = new PgArray(1042, new[] { 2 }, new object[] { "a,b", "a\"b" });
        Verify(Handler(1014, EncodingFormat.Text, 7), wide, Encoding.UTF8.GetBytes("{\"a,b\",\"a\\\"b\"}"));
        Verify(Handler(1014, EncodingFormat.Binary, 7), wide,
            Convert.FromHexString("000000010000000000000412000000020000000100000003612C6200000003612262"));
    }

    [Test]
    public void BoxesUseSemicolonsBetweenElementsAndDimensions()
    {
        var first = new PgBox(new PgPoint(1, 2), new PgPoint(0, 0));
        var second = new PgBox(new PgPoint(2, 1), new PgPoint(0, 0));
        var boxes = new PgArray(603, new[] { 2 }, new object[] { first, second });
        Verify(Handler(1020, EncodingFormat.Text), boxes, Encoding.UTF8.GetBytes("{(1,2),(0,0);(2,1),(0,0)}"));
        Verify(Handler(1020, EncodingFormat.Binary), boxes, Convert.FromHexString(
            "00000001000000000000025B0000000200000001" +
            "000000203FF0000000000000400000000000000000000000000000000000000000000000" +
            "0000002040000000000000003FF000000000000000000000000000000000000000000000"));
        Verify(Handler(1020, EncodingFormat.Text), new PgArray(603, new[] { 2, 1 }, boxes.Values),
            Encoding.UTF8.GetBytes("{{(1,2),(0,0)};{(2,1),(0,0)}}"));
    }

    [Test]
    public void EmptyRangeAndNullElements()
    {
        var ranges = new PgArray(3904, new[] { 3 }, new object?[] { new PgRange(23, 1, 4), PgRange.Empty(23), null });
        Verify(Handler(3905, EncodingFormat.Text), ranges, Encoding.UTF8.GetBytes("{\"[1,4)\",empty,NULL}"));
        Verify(Handler(3905, EncodingFormat.Binary), ranges, Convert.FromHexString(
            "000000010000000100000F400000000300000001" +
            "0000001102000000040000000100000004000000040000000101FFFFFFFF"));
    }

    [Test]
    public void EmptyMultirangeAndNullElements()
    {
        var items = new PgArray(4451, new[] { 3 }, new object?[] {
            new PgMultirange(23, new[] { new PgRange(23, 1, 4) }), new PgMultirange(23, Array.Empty<PgRange>()), null });
        Verify(Handler(6150, EncodingFormat.Text), items, Encoding.UTF8.GetBytes("{\"{[1,4)}\",\"{}\",NULL}"));
        Verify(Handler(6150, EncodingFormat.Binary), items, Convert.FromHexString(
            "0000000100000001000011630000000300000001" +
            "00000019000000010000001102000000040000000100000004000000040000000400000000FFFFFFFF"));

        var empty = new PgArray(4451, Array.Empty<int>(), Array.Empty<object>());
        Verify(Handler(6150, EncodingFormat.Text), empty, Encoding.UTF8.GetBytes("{}"));
        Verify(Handler(6150, EncodingFormat.Binary), empty, Convert.FromHexString("000000000000000000001163"));
    }

    [Test]
    public void QuotedText()
    {
        var array = new PgArray(25, new[] { 7 }, new object?[] { "", null, "null", "a,b", "{é}", " a ", "a\"b\\c" });
        Verify(Handler(1009, EncodingFormat.Text), array,
            Encoding.UTF8.GetBytes("{\"\",NULL,\"null\",\"a,b\",\"{é}\",\" a \",\"a\\\"b\\\\c\"}"));
        var input = Field(Encoding.UTF8.GetBytes(" { a\\,b , \\NULL , nUll , x\\  } "));
        var result = (PgArray)Handler(1009, EncodingFormat.Text).Read(ref input);
        Assert.That(result.Values, Is.EqualTo(new object?[] { "a,b", "NULL", null, "x " }));
    }

    [Test]
    public void EmptyAndNull()
    {
        var empty = new PgArray(25, Array.Empty<int>(), Array.Empty<object>());
        Verify(Handler(1009, EncodingFormat.Text), empty, Encoding.UTF8.GetBytes("{}"));
        Verify(Handler(1009, EncodingFormat.Binary), empty, Convert.FromHexString("000000000000000000000019"));
        Verify(Handler(1009, EncodingFormat.Binary), new PgArray(25, new[] { 2 }, new object?[] { "", null }),
            Convert.FromHexString("000000010000000100000019000000020000000100000000FFFFFFFF"));
    }

    [TestCase("{{1},{2,3}}")]
    [TestCase("{1,{2}}")]
    [TestCase("[1:3]={1,2}")]
    [TestCase("{1,}")]
    [TestCase("{{}}")]
    [TestCase("{\"a}")]
    [TestCase("{a\\")]
    [TestCase("{}x")]
    [TestCase("{{{{{{{a}}}}}}}")]
    public void InvalidText(string text)
    {
        var input = Field(Encoding.UTF8.GetBytes(text));
        Assert.Throws<FormatException>(() => Handler(1009, EncodingFormat.Text).Read(ref input));
    }

    [TestCase("00000000")]
    [TestCase("000000070000000000000017")]
    [TestCase("000000000000000200000017")]
    [TestCase("000000000000000000000019")]
    [TestCase("00000000000000000000001700")]
    [TestCase("00000002000000000000001700010000000000010001000000000001")]
    [TestCase("000000010000000000000017FFFFFFFF00000001")]
    [TestCase("000000010000000000000017000000017FFFFFFF")]
    [TestCase("0000000100000000000000170000000100000001FFFFFFFF")]
    [TestCase("0000000100000001000000170000000100000001FFFFFFFE")]
    [TestCase("00000001000000000000001700000001000000010000000400")]
    public void InvalidBinary(string hex)
    {
        var input = Field(Convert.FromHexString(hex));
        Assert.Throws<InvalidDataException>(() => Handler(1007, EncodingFormat.Binary).Read(ref input));
        Assert.That(input.ReadByte(), Is.EqualTo(42));
    }

    [Test]
    public void InvalidShapeAndElementSelection()
    {
        Assert.Throws<ArgumentException>(() => new PgArray(23, new[] { 2 }, new object[] { 1 }));
        Assert.Throws<ArgumentException>(() => new PgArray(23, new[] { 1 }, new object[] { 1 }, Array.Empty<int>()));
        var array = new PgArray(25, new[] { 1 }, new object[] { "text" });
        var output = new Buffer(new byte[64]);
        foreach (var format in Enum.GetValues<EncodingFormat>())
            Assert.Throws<InvalidCastException>(() => Handler(1015, format).Write(array, ref output));
    }
}

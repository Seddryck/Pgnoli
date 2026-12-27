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
    private static ITypeHandler Handler(int oid, EncodingFormat format)
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        return factory.Instantiate(new FieldDescription("a", 0, 0, factory.Registry.GetTypeByOid(oid), format));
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

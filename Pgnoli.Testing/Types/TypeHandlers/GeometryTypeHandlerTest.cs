using System.Buffers.Binary;
using System.Text;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types.TypeHandlers;

public class GeometryTypeHandlerTest
{
    private readonly TypeHandlerFactory factory = new(new IsoYMD());

    private ITypeHandler Handler(int oid, EncodingFormat format)
        => factory.Instantiate(new FieldDescription("g", 0, 0, factory.Registry.GetTypeByOid(oid), format));

    private static Buffer Field(byte[] payload)
    {
        var bytes = new byte[payload.Length + 5];
        BinaryPrimitives.WriteInt32BigEndian(bytes, payload.Length);
        payload.CopyTo(bytes, 4);
        bytes[^1] = 42;
        return new Buffer(bytes);
    }

    private void Verify(int oid, int size, object value, string text, string hex)
    {
        var type = factory.Registry.GetDefault(value.GetType());
        Assert.That(type.DataTypeObjectId, Is.EqualTo(oid));
        Assert.That(type.DataTypeSize, Is.EqualTo(size));
        Assert.That(type.TypeModifier, Is.EqualTo(-1));
        Check(EncodingFormat.Text, Encoding.UTF8.GetBytes(text));
        Check(EncodingFormat.Binary, Convert.FromHexString(hex));

        void Check(EncodingFormat format, byte[] payload)
        {
            var handler = Handler(oid, format);
            var input = Field(payload);
            var output = new Buffer(new byte[payload.Length + 4]);
            handler.Write(value, ref output);
            Assert.That(output.GetBytes(), Is.EqualTo(input.GetBytes()[..^1]));
            Assert.That(handler.Read(ref input), Is.EqualTo(value));
            Assert.That(input.ReadByte(), Is.EqualTo(42));
        }
    }

    [Test]
    public void ReferenceFields()
    {
        var p = new PgPoint(1, -2);
        var q = new PgPoint(0, 3);
        const string one = "3FF0000000000000", negativeTwo = "C000000000000000";
        const string zero = "0000000000000000", three = "4008000000000000";
        Verify(600, 16, new PgPoint(1, -2), "(1,-2)",
            one + negativeTwo);
        Verify(601, 32, new PgLineSegment(p, q), "[(1,-2),(0,3)]",
            one + negativeTwo + zero + three);
        Verify(602, -1, new PgPath(new[] { p, q }, false), "[(1,-2),(0,3)]",
            "0000000002" + one + negativeTwo + zero + three);
        Verify(603, 32, new PgBox(new PgPoint(1, 3), new PgPoint(0, -2)), "(1,3),(0,-2)",
            one + three + zero + negativeTwo);
        Verify(604, -1, new PgPolygon(new[] { p, q, new PgPoint(1, 3) }), "((1,-2),(0,3),(1,3))",
            "00000003" + one + negativeTwo + zero + three + one + three);
        Verify(628, 24, new PgLine(1, -2, 3), "{1,-2,3}",
            one + negativeTwo + three);
        Verify(718, 24, new PgCircle(p, 3), "<(1,-2),3>",
            one + negativeTwo + three);
        Verify(602, -1, new PgPath(new[] { p }, true), "((1,-2))", "0100000001" + one + negativeTwo);
        Verify(600, 16, new PgPoint(double.PositiveInfinity, double.NegativeInfinity),
            "(Infinity,-Infinity)", "7FF0000000000000FFF0000000000000");
        Verify(600, 16, new PgPoint(double.NaN, -0.0), "(NaN,-0)", "FFF80000000000008000000000000000");
    }

    [TestCase(600, "(1,2,3)")]
    [TestCase(600, "(1e999,2)")]
    [TestCase(601, "[(0,1)]")]
    [TestCase(602, "[]")]
    [TestCase(602, "[(0,1))")]
    [TestCase(603, "(1,2),(3,4)x")]
    [TestCase(604, "((1,2),)")]
    [TestCase(628, "{0,0,1}")]
    [TestCase(718, "<(0,0),-1>")]
    public void RejectMalformedText(int oid, string text)
    {
        var input = Field(Encoding.UTF8.GetBytes(text));
        Assert.Throws<FormatException>(() => Handler(oid, EncodingFormat.Text).Read(ref input));
    }

    [TestCase(600, "0000")]
    [TestCase(601, "")]
    [TestCase(602, "01")]
    [TestCase(602, "020000000100000000000000000000000000000000")]
    [TestCase(602, "0000000002")]
    [TestCase(603, "00")]
    [TestCase(604, "00000000")]
    [TestCase(604, "FFFFFFFF")]
    [TestCase(604, "7FFFFFFF")]
    [TestCase(604, "000000010000000000000000000000000000000000")]
    [TestCase(628, "000000000000000000000000000000003FF0000000000000")]
    [TestCase(718, "00000000000000000000000000000000BFF0000000000000")]
    public void RejectMalformedBinary(int oid, string hex)
    {
        var input = Field(Convert.FromHexString(hex));
        Assert.Throws<InvalidDataException>(() => Handler(oid, EncodingFormat.Binary).Read(ref input));
    }
}

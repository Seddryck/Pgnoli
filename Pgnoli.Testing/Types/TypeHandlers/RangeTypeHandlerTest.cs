using System.Buffers.Binary;
using System.Text;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types.TypeHandlers;

public class RangeTypeHandlerTest
{
    private static ITypeHandler Handler(int oid, EncodingFormat format)
    {
        var registry = new PgTypeRegistry();
        registry.RegisterRange(50001, 25);
        registry.RegisterMultirange(50002, 50001);
        var factory = new TypeHandlerFactory(new IsoYMD(), registry);
        return factory.Instantiate(new FieldDescription("v", 0, 0, registry.GetTypeByOid(oid), format));
    }

    private static Buffer Field(byte[] payload)
    {
        var bytes = new byte[payload.Length + 5];
        BinaryPrimitives.WriteInt32BigEndian(bytes, payload.Length);
        payload.CopyTo(bytes, 4);
        bytes[^1] = 42;
        return new Buffer(bytes);
    }

    private static void Verify(int oid, object value, string text, string hex)
    {
        Check(EncodingFormat.Text, Encoding.UTF8.GetBytes(text));
        Check(EncodingFormat.Binary, Convert.FromHexString(hex));

        void Check(EncodingFormat format, byte[] payload)
        {
            var handler = Handler(oid, format);
            var reference = Field(payload);
            var output = new Buffer(new byte[payload.Length + 4]);
            handler.Write(value, ref output);
            Assert.That(output.GetBytes(), Is.EqualTo(reference.GetBytes()[..^1]));
            Assert.That(handler.Read(ref reference), Is.EqualTo(value));
            Assert.That(reference.ReadByte(), Is.EqualTo(42));
        }
    }

    [Test]
    public void BoundsAndFlags()
    {
        Verify(3904, PgRange.Empty(23), "empty", "01");
        Verify(3904, new PgRange(23, null, null), "(,)", "18");
        Verify(3904, new PgRange(23, -2, 4), "[-2,4)", "0200000004FFFFFFFE0000000400000004");
        Verify(3904, new PgRange(23, null, 2, false, true), "(,2]", "0C0000000400000002");
        Verify(3904, new PgRange(23, 3, null, false), "(3,)", "100000000400000003");
    }

    [Test]
    public void MembersAndQuotedBounds()
    {
        Verify(4451, new PgMultirange(23, Array.Empty<PgRange>()), "{}", "00000000");
        Verify(4451, new PgMultirange(23, new[] { PgRange.Empty(23), new PgRange(23, 2, null) }),
            "{empty,[2,)}", "00000002000000010100000009120000000400000002");
        var value = new PgMultirange(25, new[] { new PgRange(25, "", "é,]\"\\") });
        Verify(50002, value, "{[\"\",\"é,]\"\"\\\\\")}", "000000010000000F020000000000000006C3A92C5D225C");
        var field = Field(Encoding.UTF8.GetBytes("{[\"\",é\\,\\]\\\"\\\\)}"));
        Assert.That(Handler(50002, EncodingFormat.Text).Read(ref field), Is.EqualTo(value));
    }

    [TestCase(3904, "")]
    [TestCase(3904, "80")]
    [TestCase(3904, "03")]
    [TestCase(3904, "1A")]
    [TestCase(3904, "0100")]
    [TestCase(3904, "00FFFFFFFF")]
    [TestCase(3904, "120000000401")]
    [TestCase(3904, "120000")]
    [TestCase(4451, "FFFFFFFF")]
    [TestCase(4451, "00000000FF")]
    [TestCase(4451, "000000010000000201")]
    [TestCase(4451, "00000001FFFFFFFF01")]
    public void InvalidBinary(int oid, string hex)
    {
        var input = Field(Convert.FromHexString(hex));
        Assert.Throws<InvalidDataException>(() => Handler(oid, EncodingFormat.Binary).Read(ref input));
        Assert.That(input.ReadByte(), Is.EqualTo(42));
    }

    [TestCase("{[1,2),}")]
    [TestCase("{[1,2)empty}")]
    [TestCase("{[\"a,b)}")]
    [TestCase("{[1,2,3)}")]
    [TestCase("{}x")]
    public void InvalidText(string text)
    {
        var input = Field(Encoding.UTF8.GetBytes(text));
        Assert.Throws<FormatException>(() => Handler(50002, EncodingFormat.Text).Read(ref input));
    }
}

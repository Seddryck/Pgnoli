using Pgnoli.Messages;
using Pgnoli.Types;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;
using System.Text;
using System.Buffers.Binary;

namespace Pgnoli.Testing.Types.TypeHandlers;

public class FieldCodecTest
{
    private static ITypeHandler Handler(int oid, EncodingFormat format, int modifier = -1)
    {
        var factory = new TypeHandlerFactory(new IsoYMD());
        return factory.Instantiate(new FieldDescription("v", 0, 0,
            factory.Registry.ReadMetadata(oid, factory.Registry.GetTypeByOid(oid).DataTypeSize, modifier), format));
    }

    private static byte[] Field(byte[] payload)
    {
        var bytes = new byte[payload.Length + 4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, payload.Length);
        payload.CopyTo(bytes, 4);
        return bytes;
    }

    private static void Check(int oid, object value, string text, string hex, int modifier = -1)
    {
        foreach (var format in Enum.GetValues<EncodingFormat>())
        {
            var handler = Handler(oid, format, modifier);
            var expected = Field(format == EncodingFormat.Text ? Encoding.UTF8.GetBytes(text) : Convert.FromHexString(hex));
            var output = new Buffer(new byte[expected.Length]);
            handler.Write(value, ref output);
            Assert.That(output.GetBytes(), Is.EqualTo(expected));
            var input = new Buffer(expected.Append((byte)42).ToArray());
            Assert.That(handler.Read(ref input), Is.EqualTo(value));
            Assert.That(input.Position, Is.EqualTo(expected.Length));
            var truncated = new Buffer(expected[..^1]);
            Assert.Catch(() => handler.Read(ref truncated));
        }
    }

    private static void Reject(int oid, string input, EncodingFormat format = EncodingFormat.Text, int modifier = -1)
    {
        var handler = Handler(oid, format, modifier);
        var buffer = new Buffer(Field(format == EncodingFormat.Text ? Encoding.UTF8.GetBytes(input) : Convert.FromHexString(input)));
        Assert.Catch(() => handler.Read(ref buffer));
    }

    [Test]
    public void Bits()
    {
        Check(1560, new PgBit("101"), "101", "00000003A0", 3);
        Check(1562, new PgVarbit("100000001"), "100000001", "000000098080", 10);
        Check(1562, new PgVarbit(""), "", "00000000");
        Reject(1562, "12");
        Reject(1560, "10", EncodingFormat.Text, 3);
        Reject(1562, "00000003E0", EncodingFormat.Binary, 2);
        Reject(1560, "00000009FF", EncodingFormat.Binary);
        Reject(1560, "FFFFFFFF", EncodingFormat.Binary);
        foreach (var format in Enum.GetValues<EncodingFormat>())
        {
            var output = new Buffer(new byte[32]);
            Assert.Throws<FormatException>(() => Handler(1560, format, 2).Write(new PgBit("1"), ref output));
            Assert.Throws<FormatException>(() => Handler(1562, format, 2).Write(new PgVarbit("111"), ref output));
        }
    }

    [Test]
    public void Documents()
    {
        Check(114, new PgJson("\"é\""), "\"é\"", "22C3A922");
        Check(3802, new PgJsonb("\"é\""), "\"é\"", "0122C3A922");
        Check(142, new PgXml("<x>é</x>"), "<x>é</x>", "3C783EC3A93C2F783E");
        Check(142, new PgXml(""), "", "");
        Reject(114, "");
        Reject(3802, "{");
        Reject(142, "<x>");
        Reject(3802, "", EncodingFormat.Binary);
        Reject(3802, "027B7D", EncodingFormat.Binary);
        Reject(3802, "01", EncodingFormat.Binary);
    }

    [Test]
    public void StringsAndBytes()
    {
        Check(25, "é", "é", "C3A9");
        Check(19, "猫", "猫", "E78CAB");
        Reject(19, new string('é', 32));
        Check(17, Array.Empty<byte>(), @"\x", "");
        Check(17, new byte[] { 0, 92, 255 }, @"\x005cff", "005cff");
        var input = new Buffer(Field(Encoding.ASCII.GetBytes(@"A\\\000\377")));
        Assert.That(Handler(17, EncodingFormat.Text).Read(ref input), Is.EqualTo(new byte[] { 65, 92, 0, 255 }));
        Reject(17, @"\400");
        Reject(17, @"\x1 0");
    }

    [Test]
    public void Uuid()
    {
        const string id = "00112233-4455-6677-8899-aabbccddeeff";
        Check(2950, Guid.Parse(id), id, "00112233445566778899AABBCCDDEEFF");
        Reject(2950, "invalid");
        Reject(2950, "00", EncodingFormat.Binary);
    }
}

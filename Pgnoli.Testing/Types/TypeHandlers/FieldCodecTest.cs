using System.Net;
using System.Net.NetworkInformation;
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

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void BpCharRejectsNulBeforeWritingField(EncodingFormat format)
    {
        var output = new Buffer(new byte[16]);
        Assert.Throws<FormatException>(() => Handler(1042, format, 5).Write('\0', ref output));
        Assert.Throws<FormatException>(() => Handler(1042, format, 7).Write("a\0b", ref output));
        Assert.That(output.Position, Is.Zero);
    }

    [Test]
    public void CharacterOidsUseDifferentWireRepresentations()
    {
        Check(18, 'x', "x", "78");
        Check(18, '\0', "", "00");
        Check(18, 'é', @"\351", "E9");
        Reject(18, "C3A9", EncodingFormat.Binary);
        Reject(18, "é");
        Check(1042, 'é', "é", "C3A9", 5);
        Check(1042, "é  ", "é  ", "C3A92020", 7);
        Check(1042, "abc", "abc", "616263");
    }

    [TestCase(114)]
    [TestCase(3802)]
    [TestCase(4072)]
    [TestCase(142)]
    [TestCase(25)]
    [TestCase(19)]
    public void MalformedUtf8IsNotReplaced(int oid)
    {
        foreach (var format in Enum.GetValues<EncodingFormat>())
        {
            var hex = (oid is 3802 or 4072) && format == EncodingFormat.Binary ? "0122FF22" : "22FF22";
            var input = new Buffer(Field(Convert.FromHexString(hex)));
            Assert.Throws<DecoderFallbackException>(() => Handler(oid, format).Read(ref input));
        }
    }

    [Test]
    public void JsonPathPreservesExpressionText()
    {
        Check(4072, new PgJsonPath("$"), "$", "0124");
        Check(4072, new PgJsonPath("$.\"café\""), "$.\"café\"", "01242E22636166C3A922");
        Assert.That(new PgJsonPath(" $. ").Value, Is.EqualTo(" $. "));
        Assert.Throws<ArgumentNullException>(() => new PgJsonPath(null!));
        Assert.Throws<FormatException>(() => new PgJsonPath("  "));
        Assert.Throws<FormatException>(() => new PgJsonPath("$\0"));
        Reject(4072, "");
        Reject(4072, "01", EncodingFormat.Binary);
    }

    [TestCase("")]
    [TestCase("0024")]
    [TestCase("0224")]
    public void JsonPathRequiresBinaryVersionOne(string hex)
    {
        var input = new Buffer(Field(Convert.FromHexString(hex)).Append((byte)42).ToArray());
        Assert.Throws<InvalidDataException>(() => Handler(4072, EncodingFormat.Binary).Read(ref input));
        Assert.That(input.ReadByte(), Is.EqualTo(42));
    }

    [Test]
    public void Temporal()
    {
        Check(1186, new PgInterval(-14, 3, -1), "-14 mons +3 days -00:00:00.000001", "FFFFFFFFFFFFFFFF00000003FFFFFFF2");
        var time = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.FromMinutes(-210)).AddTicks(10);
        Check(1184, new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(10),
            "2000-01-01 00:00:00.000001+00", "0000000000000001");
        Check(1266, time, "00:00:00.000001-03:30", "000000000000000100003138");
        var input = new Buffer(Field(Encoding.ASCII.GetBytes("1 year 2 mons -1 day +25:00:00.5")));
        Assert.That(Handler(1186, EncodingFormat.Text).Read(ref input), Is.EqualTo(new PgInterval(14, -1, 90000500000)));
        Reject(1186, "");
        Reject(1186, "1 mon 02:65:00");
        Reject(1266, "12:00:00");
        Reject(1266, "12:00:00.1234567+03");
        Reject(1266, "12:00:00+15");
    }

    [Test]
    public void Networks()
    {
        Check(869, new PgInet(IPAddress.Parse("192.0.2.1"), 24), "192.0.2.1/24", "02180004C0000201");
        Check(650, new PgCidr(IPAddress.Any, 0), "0.0.0.0/0", "0200010400000000");
        Check(650, new PgCidr(IPAddress.Parse("2001:db8::"), 32), "2001:db8::/32", "0320011020010DB8000000000000000000000000");
        Check(869, new PgInet(IPAddress.IPv6Loopback), "::1", "0380001000000000000000000000000000000001");
        Check(829, new PgMacaddr(PhysicalAddress.Parse("00112233AABB")), "00:11:22:33:aa:bb", "00112233AABB");
        Check(774, new PgMacaddr8(PhysicalAddress.Parse("0011223344556677")), "00:11:22:33:44:55:66:77", "0011223344556677");
        Reject(869, "1.2.3.4/33");
        Reject(869, "::/129");
        Reject(869, "1/8");
        Reject(650, "192.0.2.1/24");
        Reject(650, "02180104C0000201", EncodingFormat.Binary);
        Reject(869, "03180004C0000201", EncodingFormat.Binary);
        Reject(829, "00:11:22:33:44:55:66:77");
        Reject(774, "001122334455", EncodingFormat.Binary);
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
        Reject(17, @"\08");
        Reject(17, @"\080");
        Reject(17, @"\008");
        Reject(17, @"\");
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

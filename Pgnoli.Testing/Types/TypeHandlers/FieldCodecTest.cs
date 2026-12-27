using Pgnoli.Messages;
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
    public void Uuid()
    {
        const string id = "00112233-4455-6677-8899-aabbccddeeff";
        Check(2950, Guid.Parse(id), id, "00112233445566778899AABBCCDDEEFF");
        Reject(2950, "invalid");
        Reject(2950, "00", EncodingFormat.Binary);
    }
}

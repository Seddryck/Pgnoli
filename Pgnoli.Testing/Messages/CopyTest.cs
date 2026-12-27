using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Frontend;
using B = Pgnoli.Messages.Backend.Copy;
using F = Pgnoli.Messages.Frontend.Copy;

namespace Pgnoli.Testing.Messages;

public class CopyTest
{
    private static Message Read(bool client, string hex)
    {
        var bytes = Convert.FromHexString(hex);
        var frontend = new FrontendParser();
        var backend = new BackendParser(new CompatibilityTest());
        bool Try(ReadOnlySpan<byte> span, out Message? message, out int used)
            => client ? frontend.TryParse(span, out message, out used) : backend.TryParse(span, out message, out used);

        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(Try(bytes.AsSpan(0, i), out var partial, out var used), Is.False);
            Assert.That(partial, Is.Null);
            Assert.That(used, Is.Zero);
        }
        Assert.That(Try(bytes.Concat(bytes).ToArray(), out var frame, out var size), Is.True);
        Assert.That(size, Is.EqualTo(bytes.Length));
        Assert.That(frame!.Read(), Is.EqualTo(size));
        Assert.That(MessageSerializer.Serialize(frame), Is.EqualTo(bytes));
        return frame;
    }

    [Test]
    public void ImportAndAbort()
    {
        Assert.That(((B.CopyInResponse)Read(false, "47000000090000010000")).Format.Overall, Is.EqualTo(EncodingFormat.Text));
        Assert.That(((F.CopyData)Read(true, "6400000004")).Data.IsEmpty, Is.True);
        Assert.That(((F.CopyData)Read(true, "640000000600FF")).Data.ToArray(), Is.EqualTo(new byte[] { 0, 255 }));
        Assert.That(Read(true, "6300000004"), Is.TypeOf<F.CopyDone>());
        Assert.That(((F.CopyFail)Read(true, "6600000007C3A900")).Reason, Is.EqualTo("é"));
        Assert.Throws<ArgumentException>(() => F.CopyFail.Create("a\0b"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ExportAndDuplex(bool duplex)
    {
        var start = Read(false, (duplex ? "57" : "48") + "0000000B01000200000001");
        Assert.That(start, Is.TypeOf(duplex ? typeof(B.CopyBothResponse) : typeof(B.CopyOutResponse)));
        var format = ((B.CopyResponse)start).Format;
        Assert.That(format.Overall, Is.EqualTo(EncodingFormat.Binary));
        Assert.That(format.Columns, Is.EqualTo(new[] { EncodingFormat.Text, EncodingFormat.Binary }));
        Assert.That(((B.CopyData)Read(false, "6400000004")).Data.IsEmpty, Is.True);
        if (duplex)
            Assert.That(Read(true, "640000000501"), Is.TypeOf<F.CopyData>());
        Assert.That(((B.CopyData)Read(false, "6400000005FF")).Data.Span[0], Is.EqualTo(255));
        if (duplex)
            Assert.That(Read(true, "6300000004"), Is.TypeOf<F.CopyDone>());
        Assert.That(Read(false, "6300000004"), Is.TypeOf<B.CopyDone>());
    }

    [TestCase(true, "6400000003", typeof(MessageUnexpectedLengthException))]
    [TestCase(false, "6400000003", typeof(MessageUnexpectedLengthException))]
    [TestCase(true, "630000000500", typeof(MessageNotFullyConsumedException))]
    [TestCase(false, "630000000500", typeof(MessageNotFullyConsumedException))]
    [TestCase(true, "660000000578", typeof(BufferOverflowException))]
    [TestCase(false, "470000000700FFFF", typeof(InvalidDataException))]
    [TestCase(false, "4800000007000001", typeof(InvalidDataException))]
    [TestCase(false, "5700000007020000", typeof(ArgumentOutOfRangeException))]
    [TestCase(false, "47000000090000010002", typeof(ArgumentException))]
    public void RejectMalformed(bool client, string hex, Type error)
        => Assert.Throws(error, () => Read(client, hex));
}

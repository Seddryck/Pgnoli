using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;

namespace Pgnoli.Testing.Messages.Frontend.Handshake;

public class InitialRequestTest
{
    private const string Cancel = "0000001004D2162E01020304FEDCBA98";
    private const string Gss = "0000000804D21630";

    [TestCase(Cancel, typeof(CancelRequest))]
    [TestCase(Gss, typeof(GSSENCRequest))]
    public void ReadsOneCompleteRequest(string hex, Type expected)
    {
        var parser = new FrontendParser();
        var frame = Convert.FromHexString(hex);
        for (var i = 0; i < frame.Length; i++)
        {
            Assert.That(parser.TryParse(frame.AsSpan(0, i), out var partial, out var consumed), Is.False);
            Assert.That(partial, Is.Null);
            Assert.That(consumed, Is.Zero);
        }

        var input = Convert.FromHexString(hex + "5300000004");
        var request = parser.Parse(input, 0, out var length);
        Assert.That(request, Is.TypeOf(expected));
        Assert.That(length, Is.EqualTo(frame.Length));
        Assert.That(request.Length, Is.EqualTo(length));
        Assert.That(request.Read(), Is.EqualTo(length));
        Assert.That(request.Read(), Is.EqualTo(length));
        Assert.That(MessageSerializer.Serialize(request), Is.EqualTo(frame));
        Assert.That(parser.Parse(input, length, out _), Is.TypeOf<Pgnoli.Messages.Frontend.Query.Sync>());

        if (request is CancelRequest cancel)
        {
            Assert.That(cancel.Payload.ProcessId, Is.EqualTo(0x01020304));
            Assert.That(cancel.Payload.SecretKey, Is.EqualTo(-19088744));
            Assert.That(CancelRequest.Create(0x01020304, -19088744).GetBytes(), Is.EqualTo(frame));
        }
        else
            Assert.That(GSSENCRequest.Create().GetBytes(), Is.EqualTo(frame));
    }

    [TestCase("0000000804D2162E", typeof(BufferOverflowException))]
    [TestCase("0000000F04D2162E01020304FEDCBA", typeof(BufferOverflowException))]
    [TestCase("0000001104D2162E01020304FEDCBA9800", typeof(MessageNotFullyConsumedException))]
    [TestCase("0000000904D2163000", typeof(MessageNotFullyConsumedException))]
    public void RejectsWrongRequestLengthEvenWithAnotherFrameAvailable(string hex, Type error)
        => Assert.Throws(error, () => new FrontendParser().TryParse(
            Convert.FromHexString(hex + Gss), out _, out _));
}

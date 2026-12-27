using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Testing.Messages.Frontend.Query;

public class FlushTest
{
    [Test]
    public void FlushLeavesSyncAvailable()
    {
        var bytes = Convert.FromHexString("48000000045300000004");
        Assert.That(Flush.Create().GetBytes(), Is.EqualTo(bytes[..5]));
        var parser = new FrontendParser();
        Assert.That(parser.TryParse(bytes, out var flush, out var consumed), Is.True);
        Assert.That(consumed, Is.EqualTo(5));
        Assert.That(flush, Is.TypeOf<Flush>());
        Assert.That(flush!.Length, Is.EqualTo(4));
        Assert.That(flush.Read(), Is.EqualTo(5));
        Assert.That(MessageSerializer.Serialize(flush), Is.EqualTo(bytes[..5]));
        Assert.That(parser.Parse(bytes, consumed, out var length), Is.TypeOf<Sync>());
        Assert.That(length, Is.EqualTo(5));
    }

    [Test]
    public void RejectsPayload()
        => Assert.Throws<MessageNotFullyConsumedException>(() =>
            new FrontendParser().TryParse(Convert.FromHexString("480000000500"), out _, out _));
}

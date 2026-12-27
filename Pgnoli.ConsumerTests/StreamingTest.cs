using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.ConsumerTests;

public class StreamingTest
{
    private readonly FrontendParser parser = new();

    [TestCase("4800000004")]
    [TestCase("0000000804D2162F")]
    [TestCase("510000000D53454C454354203100")]
    [TestCase("0000001B0003000075736572007500646174616261736500640000")]
    public void IncompleteInputConsumesNothing(string hex)
    {
        var bytes = Convert.FromHexString(hex);
        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(parser.TryParse(bytes.AsSpan(0, i), out var message, out var consumed), Is.False);
            Assert.That(message, Is.Null);
            Assert.That(consumed, Is.Zero);
        }
        Assert.That(parser.TryParse(bytes, out var complete, out var length), Is.True);
        Assert.That(complete!.GetBytes(), Is.EqualTo(bytes));
        Assert.That(length, Is.EqualTo(bytes.Length));
    }

    [Test]
    public void DistinguishesAnUntaggedSslRequestFromStartup()
    {
        var bytes = Convert.FromHexString("0000000804D2162F5300000004");
        var message = parser.Parse(bytes, 0, out var length);
        Assert.That(message, Is.TypeOf<Pgnoli.Messages.Frontend.Handshake.SslRequest>());
        Assert.That(length, Is.EqualTo(8));
        Assert.That(MessageSerializer.Serialize(message), Is.EqualTo(bytes[..8]));
    }

    [Test]
    public void ConsumesOneOwnedFrameAtANonzeroOffset()
    {
        var bytes = Convert.FromHexString("AAAA53000000045800000004");
        var first = parser.Parse(bytes, 2, out var count);
        Assert.That(first, Is.TypeOf<Sync>());
        Assert.That(count, Is.EqualTo(5));
        Assert.That(parser.TryParse(bytes.AsSpan(2 + count), out var next, out var size), Is.True);
        Assert.That(size, Is.EqualTo(5));
        Array.Clear(bytes);
        Assert.That(first.GetBytes(), Is.EqualTo(Convert.FromHexString("5300000004")));
        Assert.That(next!.GetBytes(), Is.EqualTo(Convert.FromHexString("5800000004")));
    }

    [TestCase("5300000003")]
    [TestCase("53FFFFFFFF")]
    [TestCase("537FFFFFFF")]
    public void MalformedLengthsThrow(string hex)
        => Assert.Throws<MessageUnexpectedLengthException>(() =>
            parser.TryParse(Convert.FromHexString(hex), out _, out _));

    [Test]
    public void LargeRowGrowsAndRoundTrips()
    {
        var factory = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO"));
        var rows = new DataRowSerializer(new[] { FieldDescription.Varchar("name", EncodingFormat.Text) }, factory);
        var value = new string('é', 8192);
        var bytes = rows.Build(value).GetBytes();
        Assert.That(bytes, Has.Length.EqualTo(16384 + 11));
        Assert.That(rows.Read(bytes).Payload.Values[0], Is.EqualTo(value));
    }

    [Test]
    public void BatchAllocationsGrowLinearly()
    {
        Measure(100);
        var small = Measure(500);
        var medium = Measure(1000);
        var large = Measure(2000);
        TestContext.WriteLine($"Allocated bytes for 500, 1000 and 2000 frames: {small}, {medium}, {large}");
        Assert.That(medium, Is.LessThan(small * 2.5));
        Assert.That(large, Is.LessThan(medium * 2.5));
    }

    private long Measure(int count)
    {
        var sync = Convert.FromHexString("5300000004");
        var bytes = Enumerable.Repeat(sync, count).SelectMany(frame => frame).ToArray();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int offset = 0; offset < bytes.Length;)
        {
            parser.Parse(bytes, offset, out var consumed);
            offset += consumed;
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}

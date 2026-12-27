using System.Buffers;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Testing.Messages;

public class SequenceParserTest
{
    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> bytes) => Memory = bytes;

        public Segment Append(ReadOnlyMemory<byte> bytes)
        {
            var next = new Segment(bytes) { RunningIndex = RunningIndex + Memory.Length };
            Next = next;
            return next;
        }
    }

    [TestCase("0000001B0003000075736572007500646174616261736500640000", typeof(Startup))]
    [TestCase("510000000D53454C454354203100", typeof(Query))]
    [TestCase("70000000067800", typeof(Password))]
    [TestCase("700000000600FF", typeof(GSSResponse), AuthenticationResponse.GSSResponse)]
    [TestCase("700000000C58000000000200FF", typeof(SASLInitialResponse), AuthenticationResponse.SASLInitialResponse)]
    [TestCase("700000000600FF", typeof(SASLResponse), AuthenticationResponse.SASLResponse)]
    public void EverySplitAndEveryIncompletePrefix(string hex, Type expected,
        AuthenticationResponse response = AuthenticationResponse.Password)
    {
        var parser = new FrontendParser { ExpectedResponse = response };
        var bytes = Convert.FromHexString(hex);
        for (int i = 0; i <= bytes.Length; i++)
        {
            var first = new Segment(bytes.AsMemory(0, i));
            var last = first.Append(bytes.AsMemory(i));
            var input = new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
            if (i < bytes.Length)
            {
                Assert.That(parser.TryParse(input.Slice(0, i), out var partial, out var size), Is.False);
                Assert.That(partial, Is.Null);
                Assert.That(size, Is.Zero);
            }
            Assert.That(parser.TryParse(input, out var frame, out var count), Is.True);
            Assert.That(frame, Is.TypeOf(expected));
            Assert.That(count, Is.EqualTo(bytes.Length));
            Assert.That(MessageSerializer.Serialize(frame!), Is.EqualTo(bytes));
        }
    }

    [Test]
    public void OneByteSegmentsCanBeReusedImmediately()
    {
        var bytes = Convert.FromHexString("510000000D53454C4543542031005300000004");
        var first = new Segment(bytes.AsMemory(0, 1));
        var last = first;
        for (int i = 1; i < bytes.Length; i++)
            last = last.Append(bytes.AsMemory(i, 1));
        var input = new ReadOnlySequence<byte>(first, 0, last, 1);
        var parser = new FrontendParser();
        Assert.That(parser.TryParse(input, out var query, out var count, 14), Is.True);
        Assert.That(count, Is.EqualTo(14));
        Assert.That(parser.TryParse(input.Slice(count), out var sync, out _, 5), Is.True);
        Array.Clear(bytes);
        Assert.That(((Query)query!).Payload.Sql, Is.EqualTo("SELECT 1"));
        Assert.That(query.GetBytes(), Is.EqualTo(Convert.FromHexString("510000000D53454C454354203100")));
        Assert.That(sync, Is.TypeOf<Sync>());
    }
}

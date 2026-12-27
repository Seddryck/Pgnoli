using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;

namespace Pgnoli.Testing.Messages;

public class AuthenticationExchangeTest
{
    [TestCase("520000000D0000000A5800590000", true)]
    [TestCase("700000000600FF", false)]
    public void ReadsOneFrame(string hex, bool backend)
    {
        var bytes = Convert.FromHexString(hex);
        var server = new BackendParser(new CompatibilityTest());
        var client = new FrontendParser { ExpectedResponse = AuthenticationResponse.GSSResponse };
        bool Read(ReadOnlySpan<byte> span, out Message? m, out int n)
            => backend ? server.TryParse(span, out m, out n) : client.TryParse(span, out m, out n);

        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(Read(bytes.AsSpan(0, i), out var partial, out var count), Is.False);
            Assert.That(partial, Is.Null);
            Assert.That(count, Is.Zero);
        }
        Assert.That(Read(bytes.Concat(bytes).ToArray(), out var result, out var consumed), Is.True);
        Assert.That(consumed, Is.EqualTo(bytes.Length));
        Assert.That(result!.Read(), Is.EqualTo(consumed));
        if (backend)
            Assert.That(((SASL)result).Mechanisms, Is.EqualTo(new[] { "X", "Y" }));
        else
            Assert.That(((GSSResponse)result).Data, Is.EqualTo(new byte[] { 0, 255 }));
        Assert.That(MessageSerializer.Serialize(result), Is.EqualTo(bytes));
    }

    [TestCase("52000000090000000A00")]
    [TestCase("520000000A0000000A5800")]
    [TestCase("52000000090000000700")]
    public void RejectsMalformedChallenge(string hex)
        => Assert.Catch(() => new BackendParser(new CompatibilityTest()).Parse(Convert.FromHexString(hex)));

    [TestCase("700000000A5800FFFFFFFE")]
    [TestCase("700000000A580000000001")]
    [TestCase("700000000B5800FFFFFFFF00")]
    [TestCase("70000000090000000000")]
    public void RejectsMalformedInitialResponse(string hex)
        => Assert.Catch(() => new FrontendParser { ExpectedResponse = AuthenticationResponse.SASLInitialResponse }
            .Parse(Convert.FromHexString(hex), 0, out _));

    [TestCase("FFFFFFFF", true)]
    [TestCase("00000000", false)]
    public void OptionalResponse(string length, bool absent)
    {
        var bytes = Convert.FromHexString("700000000A5800" + length);
        var parser = new FrontendParser { ExpectedResponse = AuthenticationResponse.SASLInitialResponse };
        var reply = (SASLInitialResponse)parser.Parse(bytes, 0, out _);
        Assert.That(reply.Mechanism, Is.EqualTo("X"));
        Assert.That(reply.Data == null, Is.EqualTo(absent));
        Assert.That(SASLInitialResponse.Create("X", absent ? null : Array.Empty<byte>()).GetBytes(), Is.EqualTo(bytes));
    }
}

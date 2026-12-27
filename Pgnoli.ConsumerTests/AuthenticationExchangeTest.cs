using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;

namespace Pgnoli.ConsumerTests;

public class AuthenticationExchangeTest
{
    [Test]
    public void ChallengeAndReplyAreSnapshots()
    {
        var builder = SASL.Message.WithMechanism("UNKNOWN");
        var offer = builder.Build();
        builder.WithMechanism("NEXT");
        Assert.That(offer.Mechanisms, Is.EqualTo(new[] { "UNKNOWN" }));
        var bytes = new byte[] { 0, 255 };
        var initial = SASLInitialResponse.Message("UNKNOWN");
        var absent = initial.Build();
        Assert.That(initial.WithData(bytes).Build().Data, Is.EqualTo(bytes));
        Assert.That(absent.Data, Is.Null);
        var reply = SASLResponse.Create(bytes);
        bytes[1] = 0;
        reply.Data[1] = 0;
        var parser = new FrontendParser { ExpectedResponse = AuthenticationResponse.SASLResponse };
        var parsed = (SASLResponse)parser.Parse(MessageSerializer.Serialize(reply), 0, out _);
        Assert.That(parsed.Data, Is.EqualTo(new byte[] { 0, 255 }));
    }
}

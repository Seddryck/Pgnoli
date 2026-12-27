using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using B = Pgnoli.Messages.Backend.Copy;
using F = Pgnoli.Messages.Frontend.Copy;

namespace Pgnoli.ConsumerTests;

public class CopyMessageTest
{
    [Test]
    public void PublicCopyFramesSnapshotInputs()
    {
        var columns = new[] { EncodingFormat.Binary };
        var format = new CopyFormat(EncodingFormat.Binary, columns);
        columns[0] = EncodingFormat.Text;
        Assert.That(B.CopyBothResponse.Message(format).Build().Format.Columns.Single(), Is.EqualTo(EncodingFormat.Binary));
        var payload = new byte[] { 0, 255 };
        var builder = B.CopyData.Message(payload);
        var first = builder.Build();
        payload[1] = 1;
        Assert.That(Convert.ToHexString(MessageSerializer.Serialize(first)), Is.EqualTo("640000000600FF"));
        Assert.That(builder.Build().Data.Span[1], Is.EqualTo(1));
        var failure = F.CopyFail.Message("stop").Build();
        var parsed = new FrontendParser().Parse(failure.GetBytes(), 0, out _);
        Assert.That(((F.CopyFail)parsed).Reason, Is.EqualTo("stop"));
    }
}

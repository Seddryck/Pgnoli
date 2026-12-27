using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.ConsumerTests;

public class MigrationTest
{
    [TestCase(EncodingFormat.Text, "3432", "420000001400000000000100000002343200010000")]
    [TestCase(EncodingFormat.Binary, "0000002A", "42000000180000000100010001000000040000002A00010000")]
    [TestCase(EncodingFormat.Text, null, "4200000012000000000001FFFFFFFF00010000")]
    public void BindPeerLayout(EncodingFormat format, string? value, string frame)
    {
        var bytes = Convert.FromHexString(frame);
        var parameter = value == null ? null : Convert.FromHexString(value);
        var bind = (Bind)new FrontendParser().Parse(bytes, 0, out var length);
        Assert.That(length, Is.EqualTo(bytes.Length));
        Assert.That(bind.Payload.Parameters.Single().EncodingFormat, Is.EqualTo(format));
        Assert.That(bind.Payload.Parameters.Single().Value, Is.EqualTo(parameter));
        Assert.That(bind.Payload.ResultsFormat.GetAll(), Is.EqualTo(new[] { EncodingFormat.Text }));
        Assert.That(Bind.UnnamedPortal.WithParameter(format, parameter).Build().GetBytes(), Is.EqualTo(bytes));
        Assert.That(MessageSerializer.Serialize(bind), Is.EqualTo(bytes));
    }
}

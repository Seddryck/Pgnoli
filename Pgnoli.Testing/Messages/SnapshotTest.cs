using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Testing.Messages;

public class SnapshotTest
{
    [Test]
    public void ReusingBuildersDoesNotChangeEarlierMessages()
    {
        var parse = Parse.Sql("SELECT 1");
        var first = parse.Build();
        parse.WithParameterType(23);
        var startup = Startup.Message("user", "database");
        var initial = startup.Build();
        startup.WithOption("extra", "true");
        var row = RowDescription.Message.With<int>("a", EncodingFormat.Binary);
        var fields = row.Build();
        row.With<int>("b", EncodingFormat.Text);

        Assert.That(first.Payload.ParameterTypes, Is.Empty);
        Assert.That(initial.Payload.Options.ContainsKey("extra"), Is.False);
        Assert.That(fields.Payload.Fields, Has.Count.EqualTo(1));
    }

    [Test]
    public void BuiltAndParsedMessagesOwnTheirBytes()
    {
        var data = new byte[] { 1, 2 };
        var builder = Bind.UnnamedPortal.WithParameter(EncodingFormat.Binary, data)
            .WithResultFormat(EncodingFormat.Text);
        var message = builder.Build();
        builder.WithResultFormat(EncodingFormat.Binary);
        data[0] = 9;
        var bytes = message.GetBytes();
        var parsed = (Bind)new FrontendParser().Parse(bytes, 0, out _);
        Array.Clear(bytes);
        foreach (var item in new[] { message, parsed })
        {
            item.Payload.Parameters[0].Value![0] = 5;
            Assert.That(item.Payload.Parameters[0].Value, Is.EqualTo(new byte[] { 1, 2 }));
            Assert.That(item.Payload.ResultsFormat.Length, Is.EqualTo(1));
            Assert.That(item.GetBytes()[0], Is.EqualTo((byte)'B'));
        }
    }
}

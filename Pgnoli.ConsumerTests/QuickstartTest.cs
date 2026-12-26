using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.ConsumerTests;

public class QuickstartTest
{
    [Test]
    public void ReadQueryAndContinueToNextMessage()
    {
        var bytes = Convert.FromHexString("510000000D53454C4543542031005300000004");
        var parser = new FrontendParser();
        var message = parser.Parse(bytes, 0, out var consumed);
        if (message is Query query)
            Console.WriteLine(query.Payload.Sql);
        Assert.That(((Query)message).Payload.Sql, Is.EqualTo("SELECT 1"));
        Assert.That(consumed, Is.EqualTo(14));
        Assert.That(parser.Parse(bytes, consumed, out var next), Is.TypeOf<Sync>());
        Assert.That(consumed + next, Is.EqualTo(bytes.Length));
        Assert.That(ReadyForQuery.Idle.Build().GetBytes(), Is.EqualTo(Convert.FromHexString("5A0000000549")));
    }

    [Test]
    public void BuildResultForOneInteger()
    {
        var schema = RowDescription.Message.With<int>("n", EncodingFormat.Binary).Build();
        var style = new DateStyleFactory().Instantiate("ISO, YMD");
        var handlers = new TypeHandlerFactory(style);
        var row = new DataRow.DataRowBuilder(schema.Payload.Fields.ToArray(), handlers)
            .With(42)
            .Build();
        Assert.That(schema.GetBytes(), Is.EqualTo(Convert.FromHexString(
            "540000001A00016E00000000000000000000170004000000000001")));
        Assert.That(row.GetBytes(), Is.EqualTo(Convert.FromHexString("440000000E0001000000040000002A")));
    }
}

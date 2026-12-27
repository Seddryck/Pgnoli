using NUnit.Framework;
// sample:imports
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;
// end-sample

namespace Pgnoli.ConsumerTests;

public class QuickstartTest
{
    [Test]
    public void FirstResponse()
    {
        // sample:first-response
        var input = Convert.FromHexString("510000000E53454C45435420343200");
        var parser = new FrontendParser();
        var query = (Query)parser.Parse(input, 0, out var consumed);
        if (query.Payload.Sql != "SELECT 42")
            throw new InvalidOperationException("Only SELECT 42 is configured.");

        var schema = RowDescription.Message.With<int>("n", EncodingFormat.Text).Build();
        var handlers = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));
        var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
        var row = rows.Build(42);
        Message[] response = { schema, row, CommandComplete.Create("SELECT", 1), ReadyForQuery.Create('I') };
        Console.WriteLine($"{query.Payload.Sql} ({consumed} bytes)");
        foreach (var message in response)
            Console.WriteLine($"{message.GetType().Name} {Convert.ToHexString(message.GetBytes())}");
        // end-sample

        Assert.That(consumed, Is.EqualTo(15));
        Assert.That(rows.Read(row.GetBytes()).Payload.Values.Single(), Is.EqualTo(42));
        Assert.That(response.Select(m => Convert.ToHexString(m.GetBytes())), Is.EqualTo(new[]
        {
            "540000001A00016E00000000000000000000170004000000000000",
            "440000000C0001000000023432",
            "430000000D53454C454354203100",
            "5A0000000549"
        }));
    }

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

using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;
// sample:session-imports
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
// end-sample

namespace Pgnoli.ConsumerTests;

public class SessionTest
{
    [Test]
    public void OneConnectionServesSeveralCommands()
    {
        // sample:startup
        var parser = new FrontendParser();
        var trace = new List<string>();
        var output = new List<byte[]>();
        Message Receive(byte[] input)
        {
            var message = parser.Parse(input, 0, out var length);
            if (length != input.Length) throw new InvalidDataException();
            trace.Add(message.GetType().Name);
            return message;
        }
        void Send(Message message)
        {
            trace.Add(message.GetType().Name);
            output.Add(message.GetBytes());
        }
        void Finish()
        {
            Send(ReadyForQuery.Create('I'));
            Console.WriteLine(string.Join(" ", trace));
            trace.Clear();
        }

        var startup = (Startup)Receive(Convert.FromHexString(
            "0000001B0003000075736572007500646174616261736500640000"));
        // Only this in-memory fixture is trusted. A real host authenticates the peer.
        if (startup.Payload.Options["user"] != "u" || startup.Payload.Options["database"] != "d")
            throw new InvalidOperationException();
        Send(Ok.Create());
        Send(ParameterStatus.ClientEncoding("UTF8").Build());
        Finish();
        // end-sample
        Assert.That(output.Select(b => (char)b[0]), Is.EqualTo("RSZ".ToCharArray()));

        // sample:simple
        var handlers = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));
        var schema = RowDescription.Message.With<int>("n", EncodingFormat.Text).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
        void Simple(byte[] input)
        {
            var query = (Query)Receive(input);
            if (query.Payload.Sql == "SELECT 42")
            {
                Send(schema);
                Send(rows.Build(42));
                Send(CommandComplete.Select(1).Build());
            }
            else
                Send(ErrorResponse.Error("0A000", "Unsupported query").Build());
            Finish();
        }

        Simple(Query.Create("SELECT 42").GetBytes());
        Simple(Query.Create("SELECT 0").GetBytes());
        // end-sample
        Assert.That(rows.Read(output[4]).Payload.Values.Single(), Is.EqualTo(42));
        Assert.That(output.Skip(3).Select(b => (char)b[0]), Is.EqualTo("TDCZEZ".ToCharArray()));

        var binaryRows = RunExtendedQuery(Receive, Send, Finish, handlers);
        Assert.That(output.Skip(9).Select(b => (char)b[0]), Is.EqualTo("12TDCZ".ToCharArray()));
        Assert.That(output[12], Is.EqualTo(Convert.FromHexString("440000000E0001000000040000002A")));
        Assert.That(binaryRows.Read(output[12]).Payload.Values.Single(), Is.EqualTo(42));

        // sample:result-set
        var list = (Query)Receive(Query.Create("SELECT n, label").GetBytes());
        if (list.Payload.Sql != "SELECT n, label") throw new InvalidDataException();
        var fields = RowDescription.Message.With<int>("n", EncodingFormat.Text)
            .With<string>("label", EncodingFormat.Text).Build();
        var batch = new DataRowSerializer(fields.Payload.Fields, handlers);
        string?[] labels = { "answer", null, "" };
        Send(fields);
        for (int i = 0; i < labels.Length; i++)
            Send(batch.Build(42 + i, labels[i]));
        Send(CommandComplete.Select(labels.Length).Build());
        Finish();
        // end-sample
        Assert.That(output.Skip(15).Select(b => (char)b[0]), Is.EqualTo("TDDDCZ".ToCharArray()));
        for (int i = 0; i < labels.Length; i++)
            Assert.That(batch.Read(output[16 + i]).Payload.Values, Is.EqualTo(new object?[] { 42 + i, labels[i] }));
        Assert.That(output[19], Is.EqualTo(Convert.FromHexString("430000000D53454C454354203300")));
    }

    private static DataRowSerializer RunExtendedQuery(Func<byte[], Message> Receive,
        Action<Message> Send, Action Finish, TypeHandlerFactory handlers)
    {
        // sample:extended
        var statement = (Parse)Receive(Parse.Sql("SELECT $1").Named("s")
            .WithParameterType(23).Build().GetBytes());
        if (statement.Payload.Sql != "SELECT $1" || statement.Payload.ParameterTypes.Single() != 23)
            throw new InvalidDataException();
        Send(ParseComplete.Create());

        var portal = (Bind)Receive(Bind.Portal("p", "s")
            .WithParameter(EncodingFormat.Text, System.Text.Encoding.UTF8.GetBytes("42"))
            .WithAllResultsAsBinary().Build().GetBytes());
        var parameter = portal.Payload.Parameters.Single();
        if (portal.Payload.Source != statement.Payload.Name || parameter.EncodingFormat != EncodingFormat.Text)
            throw new InvalidDataException();
        object? value = parameter.Value is byte[] bytes
            ? int.Parse(System.Text.Encoding.UTF8.GetString(bytes), System.Globalization.CultureInfo.InvariantCulture)
            : null;
        var format = portal.Payload.ResultsFormat.GetAll().Single();
        var result = RowDescription.Message.With<int>("n", format).Build();
        var binaryRows = new DataRowSerializer(result.Payload.Fields, handlers);
        Send(BindComplete.Create());

        var describe = (Describe)Receive(Describe.Portal("p").Build().GetBytes());
        if (describe.Payload.PortalType != PortalType.Portal || describe.Payload.Name != portal.Payload.Destination)
            throw new InvalidDataException();
        Send(result);
        var execute = (Execute)Receive(Execute.Create("p", 0).GetBytes());
        if (execute.Payload.Name != portal.Payload.Destination || execute.Payload.MaxRowCount != 0)
            throw new InvalidDataException();
        Send(binaryRows.Build(value));
        Send(CommandComplete.Select(1).Build());
        if (Receive(Sync.Create().GetBytes()) is Sync)
            Finish();
        // end-sample
        return binaryRows;
    }
}

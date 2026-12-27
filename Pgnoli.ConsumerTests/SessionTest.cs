using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Query;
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
        var startup = (Startup)Receive(Convert.FromHexString(
            "0000001B0003000075736572007500646174616261736500640000"));
        // Only this in-memory fixture is trusted. A real host authenticates the peer.
        if (startup.Payload.Options["user"] != "u" || startup.Payload.Options["database"] != "d")
            throw new InvalidOperationException();
        using var session = new SessionContext(startup);
        void Finish()
        {
            Send(session.Ready());
            Console.WriteLine(string.Join(" ", trace));
            trace.Clear();
        }

        Send(Ok.Create());
        Send(ParameterStatus.ClientEncoding(session.ClientEncoding).Build());
        Finish();
        // end-sample
        Assert.That(output.Select(b => (char)b[0]), Is.EqualTo("RSZ".ToCharArray()));

        // sample:simple
        var schema = RowDescription.Message.With<int>("n", EncodingFormat.Text).Build();
        var rows = session.UseRows(schema.Payload.Fields);
        void Simple(byte[] input)
        {
            var query = (Query)Receive(input);
            session.BeginSimpleQuery();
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

        var binaryRows = RunExtendedQuery(Receive, Send, Finish, session);
        Assert.That(output.Skip(9).Select(b => (char)b[0]), Is.EqualTo("12TDCZ".ToCharArray()));
        Assert.That(output[12], Is.EqualTo(Convert.FromHexString("440000000E0001000000040000002A")));
        Assert.That(binaryRows.Read(output[12]).Payload.Values.Single(), Is.EqualTo(42));

        // sample:result-set
        var list = (Query)Receive(Query.Create("SELECT n, label").GetBytes());
        session.BeginSimpleQuery();
        if (list.Payload.Sql != "SELECT n, label") throw new InvalidDataException();
        var fields = RowDescription.Message.With<int>("n", EncodingFormat.Text)
            .With<string>("label", EncodingFormat.Text).Build();
        var batch = session.UseRows(fields.Payload.Fields);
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
        Action<Message> Send, Action Finish, SessionContext session)
    {
        // sample:extended
        var statement = (Parse)Receive(Parse.Sql("SELECT $1").Named("s")
            .WithParameterType(23).Build().GetBytes());
        if (statement.Payload.Sql != "SELECT $1" || statement.Payload.ParameterTypes.Single() != 23)
            throw new InvalidDataException();
        session.Prepare(statement, new[] { FieldDescription.Int("n", EncodingFormat.Text) });
        Send(ParseComplete.Create());

        var bind = (Bind)Receive(Bind.Portal("p", "s")
            .WithParameter(EncodingFormat.Text, System.Text.Encoding.UTF8.GetBytes("42"))
            .WithAllResultsAsBinary().Build().GetBytes());
        var portal = session.BindPortal(bind);
        var parameter = portal.Binding.Parameters.Single();
        if (parameter.EncodingFormat != EncodingFormat.Text)
            throw new InvalidDataException();
        object? value = parameter.Value is byte[] bytes
            ? int.Parse(System.Text.Encoding.UTF8.GetString(bytes), System.Globalization.CultureInfo.InvariantCulture)
            : null;
        Send(BindComplete.Create());

        var describe = (Describe)Receive(Describe.Portal("p").Build().GetBytes());
        if (describe.Payload.PortalType != PortalType.Portal)
            throw new InvalidDataException();
        var result = RowDescription.Using(session.Registry)
            .With(session.GetPortal(describe.Payload.Name).Fields.Single()).Build();
        Send(result);
        var execute = (Execute)Receive(Execute.Create("p", 0).GetBytes());
        if (execute.Payload.MaxRowCount != 0)
            throw new InvalidDataException();
        var active = session.BeginExecute(execute.Payload.Name);
        var binaryRows = session.UseRows(active.Fields);
        Send(binaryRows.Build(value));
        Send(CommandComplete.Select(1).Build());
        if (Receive(Sync.Create().GetBytes()) is Sync)
        {
            session.Sync();
            Finish();
        }
        // end-sample
        return binaryRows;
    }
}

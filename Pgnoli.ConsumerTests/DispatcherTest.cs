using Pgnoli.Server;
using Pgnoli.Types.PgTypes;
using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.ConsumerTests;

public class DispatcherTest
{
    private sealed class Output : IMessageOutput
    {
        public List<string> Trace { get; } = new();

        public ValueTask WriteAsync(Message message, CancellationToken token)
        {
            Trace.Add(Convert.ToHexString(message.GetBytes()));
            return default;
        }

        public ValueTask FlushAsync(CancellationToken token)
        {
            Trace.Add("flush");
            return default;
        }
    }

    private sealed class TestLogin : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(AuthenticationResult.Accept());
    }

    private sealed class Results : SimpleQueryHandler
    {
        public int Resolutions;

        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        {
            session.SetDateStyle("German");
            var type = new PgType(51000, 4, -1);
            session.Registry.Register<int>(type, null, () =>
            {
                Resolutions++;
                return session.TypeHandlerFactory.Instantiate(FieldDescription.Int("n", EncodingFormat.Binary));
            }, defaultForClr: false);
            var id = new FieldDescription("id", 0, 0, type, EncodingFormat.Binary);
            return new(PgResponseWriter.Stream(async (response, ct) =>
            {
                await response.WriteScalarAsync("day", new DateOnly(2024, 3, 12), ct);
                var people = new[] { (Id: 1, Name: "Alice"), (Id: 2, Name: "Bob") };
                await response.WriteResultAsync(people, schema => schema
                    .Column(id, person => person.Id)
                    .Column("name", person => person.Name), ct);
            }));
        }
    }

    [Test]
    public async Task ServerProjectsRowsWithSessionSettings()
    {
        var output = new Output();
        var results = new Results();
        using var dispatcher = new MessageDispatcher(output, authentication: new TestLogin(), simple: results);
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        output.Trace.Clear();
        await dispatcher.DispatchAsync(Query.Create("select day; select id, name from people"));
        Assert.That(results.Resolutions, Is.EqualTo(1));
        Assert.That(output.Trace[1], Is.EqualTo("440000001400010000000A31322E30332E32303234"));
        Assert.That(output.Trace[4], Is.EqualTo("44000000170002000000040000000100000005416C696365"));
        Assert.That(output.Trace[5], Is.EqualTo("44000000150002000000040000000200000003426F62"));
        Assert.That(output.Trace[6], Is.EqualTo("430000000D53454C454354203200"));
        Assert.That(output.Trace.Skip(7), Is.EqualTo(new[] { "5A0000000549", "flush" }));
    }

    private sealed class BeginHandler : SimpleQueryHandler
    {
        public override async ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            if (query.Payload.Sql != "BEGIN")
                return QueryResult.Fail(ErrorResponse.Error("42601", "x").Build());

            session.ReportTransaction(TransactionStatus.InTransaction);
            return QueryResult.Complete(CommandComplete.Create("BEGIN"));
        }
    }

    [Test]
    public async Task IndependentConnectionsCanShareStatelessHandlers()
    {
        var handler = new BeginHandler();
        async Task<List<string>> Run(string sql)
        {
            var output = new Output();
            using var dispatcher = new MessageDispatcher(output, authentication: new TestLogin(), simple: handler);
            await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
            await dispatcher.DispatchAsync(Query.Create(sql));
            await dispatcher.DispatchAsync(Terminate.Create());
            return output.Trace;
        }

        var traces = await Task.WhenAll(Run("BEGIN"), Run("unknown"));
        Assert.That(traces[0], Is.EqualTo(new[] { "520000000800000000", "5A0000000549", "flush",
            "430000000A424547494E00", "5A0000000554", "flush" }));
        Assert.That(traces[1], Is.EqualTo(new[] { "520000000800000000", "5A0000000549", "flush",
            "4500000016534552524F5200433432363031004D780000", "5A0000000549", "flush" }));
    }
}

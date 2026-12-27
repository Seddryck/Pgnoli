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

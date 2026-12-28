using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.ConsumerTests;

public class CancellationTest
{
    private sealed class Sink : IMessageOutput
    {
        public Action? OnWrite { get; set; }
        public List<Message> Frames { get; } = new();
        public ValueTask WriteAsync(Message message, CancellationToken token)
        {
            Frames.Add(message);
            OnWrite?.Invoke();
            token.ThrowIfCancellationRequested();
            return default;
        }
        public ValueTask FlushAsync(CancellationToken token) => default;
    }

    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(AuthenticationResult.Accept());
    }

    private sealed class Block : SimpleQueryHandler
    {
        public CancellationToken Active;
        public override async ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        {
            Active = token;
            await Task.Delay(Timeout.Infinite, token);
            return QueryResult.Complete();
        }
    }

    private sealed class StreamCommand : SimpleQueryHandler
    {
        public Action? BeforeWrite { get; init; }

        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
            => new(QueryResult.Stream(async (output, ct) =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                BeforeWrite?.Invoke();
                await output.WriteAsync(CommandComplete.Select(1).Build(), linked.Token);
                return QueryResult.Complete();
            }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task LinkedCancellationOnlyRecoversBeforeTransportWrite(bool duringWrite)
    {
        var registry = new QueryCancellationRegistry();
        var sink = new Sink();
        void Cancel()
        {
            var key = sink.Frames.OfType<BackendKeyData>().Single().Payload;
            registry.Cancel(CancelRequest.Create(key.ProcessId, key.SecretKey));
        }

        var handler = new StreamCommand { BeforeWrite = duringWrite ? null : Cancel };
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), simple: handler)
            { Cancellations = registry };
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        int startupCount = sink.Frames.Count;
        var query = Query.Create("select 1");

        if (duringWrite)
        {
            // The sink has already accepted the frame when cancellation interrupts its flush.
            sink.OnWrite = Cancel;
            Assert.CatchAsync<OperationCanceledException>(async () => await dispatcher.DispatchAsync(query));
            Assert.That(dispatcher.Session, Is.Null);
            Assert.That(sink.Frames.Skip(startupCount).Single(), Is.TypeOf<CommandComplete>());
        }
        else
        {
            await dispatcher.DispatchAsync(query);
            Assert.That(dispatcher.Session, Is.Not.Null);
            Assert.That(sink.Frames[startupCount], Is.TypeOf<ErrorResponse>());
            Assert.That(((ErrorResponse)sink.Frames[startupCount]).Payload.SqlState, Is.EqualTo("57014"));
            Assert.That(sink.Frames.Last(), Is.TypeOf<ReadyForQuery>());
        }
    }

    private sealed class StreamRows : ExtendedQueryHandler
    {
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
            => new(QueryResult.Stream(async (_, ct) =>
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                finally { session.ReportTransaction(TransactionStatus.FailedTransaction); }
                return QueryResult.Complete();
            }));
    }

    [Test]
    public async Task MixedVersionsUseIndependentKeys()
    {
        var registry = new QueryCancellationRegistry();
        var sink = new Sink();
        var handler = new Block();
        using var legacy = new MessageDispatcher(ProtocolVersions.Both, sink, authentication: new Login())
            { Cancellations = registry };
        using var modern = new MessageDispatcher(ProtocolVersions.Both, sink, authentication: new Login(), simple: handler)
            { Cancellations = registry };
        await legacy.DispatchAsync(Startup.Message("u", "d").Build());
        await modern.DispatchAsync(Startup.Message("3.2", "u", "d").Build());
        var keys = sink.Frames.OfType<BackendKeyData>().Select(m => m.Payload).ToArray();
        Assert.That(keys[0].GetSecretKeyBytes(), Has.Length.EqualTo(4));
        var key = keys[1].GetSecretKeyBytes();
        Assert.That(key, Has.Length.EqualTo(32));
        var pending = modern.DispatchAsync(Query.Create("wait")).AsTask();
        registry.Cancel(CancelRequest.Create(keys[1].ProcessId, key[..4]));
        key[^1] ^= 1;
        registry.Cancel(CancelRequest.Create(keys[1].ProcessId, key));
        Assert.That(handler.Active.IsCancellationRequested, Is.False);
        registry.Cancel(CancelRequest.Create(keys[1].ProcessId, keys[1].GetSecretKeyBytes()));
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.That(((ErrorResponse)sink.Frames[^2]).Payload.SqlState, Is.EqualTo("57014"));
    }

    [Test]
    public async Task IsolatesOperationsAndSessions()
    {
        var registry = new QueryCancellationRegistry();
        var sink = new Sink();
        var first = new Block();
        var second = new Block();
        using var a = new MessageDispatcher(sink, authentication: new Login(), simple: first) { Cancellations = registry };
        using var b = new MessageDispatcher(sink, authentication: new Login(), simple: second) { Cancellations = registry };
        await a.DispatchAsync(Startup.Message("u", "d").Build());
        await b.DispatchAsync(Startup.Message("u", "d").Build());
        var keys = sink.Frames.OfType<BackendKeyData>().Select(m => m.Payload).ToArray();
        var cancel = CancelRequest.Create(keys[0].ProcessId, keys[0].SecretKey);
        registry.Cancel(cancel);
        var query = Query.Create("wait");
        var one = a.DispatchAsync(query).AsTask();
        var two = b.DispatchAsync(query).AsTask();
        registry.Cancel(CancelRequest.Create(0, 0));
        registry.Cancel(CancelRequest.Create(keys[0].ProcessId, ~keys[0].SecretKey));
        Assert.That(first.Active.IsCancellationRequested, Is.False);
        registry.Cancel(cancel);
        await one.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.That(second.Active.IsCancellationRequested, Is.False);
        Assert.That(sink.Frames[^2], Is.TypeOf<ErrorResponse>());
        Assert.That(((ErrorResponse)sink.Frames[^2]).Payload.SqlState, Is.EqualTo("57014"));
        Assert.That(sink.Frames[^1], Is.TypeOf<ReadyForQuery>());
        registry.Cancel(cancel);
        var next = a.DispatchAsync(query).AsTask();
        Assert.That(first.Active.IsCancellationRequested, Is.False);
        registry.Cancel(cancel);
        await next.WaitAsync(TimeSpan.FromSeconds(3));
        a.Dispose();
        registry.Cancel(cancel);
        registry.Cancel(CancelRequest.Create(keys[1].ProcessId, keys[1].SecretKey));
        await two.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Test]
    public async Task ConcurrentCancellationAndCompletionLeaveNextOperationUsable()
    {
        var registry = new QueryCancellationRegistry();
        var sink = new Sink();
        var handler = new Block();
        using var session = new MessageDispatcher(sink, authentication: new Login(), simple: handler)
            { Cancellations = registry };
        await session.DispatchAsync(Startup.Message("u", "d").Build());
        var key = sink.Frames.OfType<BackendKeyData>().Single().Payload;
        var cancel = CancelRequest.Create(key.ProcessId, key.SecretKey);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pending = session.DispatchAsync(Query.Create("wait"), timeout.Token).AsTask();
        var token = handler.Active;
        var signals = Enumerable.Range(0, 8).Select(_ => Task.Run(() => registry.Cancel(cancel))).ToArray();
        await pending;
        await Task.WhenAll(signals);
        Assert.That(token.IsCancellationRequested, Is.True);
        var retry = session.DispatchAsync(Query.Create("retry"), timeout.Token).AsTask();
        Assert.That(handler.Active.IsCancellationRequested, Is.False);
        registry.Cancel(cancel);
        await retry;
    }

    [Test]
    public async Task CancelledStreamDiscardsUntilSync()
    {
        var registry = new QueryCancellationRegistry();
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), extended: new StreamRows())
            { Cancellations = registry };
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        var key = sink.Frames.OfType<BackendKeyData>().Single().Payload;
        await dispatcher.DispatchAsync(Parse.Sql("wait").Build());
        await dispatcher.DispatchAsync(Bind.UnnamedPortal.Build());
        sink.Frames.Clear();
        var pending = dispatcher.DispatchAsync(Execute.Create("", 0)).AsTask();
        registry.Cancel(CancelRequest.Create(key.ProcessId, key.SecretKey));
        await pending.WaitAsync(TimeSpan.FromSeconds(3));
        await dispatcher.DispatchAsync(Parse.Sql("skipped").Build());
        Assert.That(sink.Frames.Single(), Is.TypeOf<ErrorResponse>());
        await dispatcher.DispatchAsync(Sync.Create());
        Assert.That(sink.Frames.Last().GetBytes(), Is.EqualTo(Convert.FromHexString("5A0000000545")));
    }
}

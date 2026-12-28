using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Testing;

public class MessageDispatcherTest
{
    private static Startup Login => Startup.Message("u", "d").Build();
    private const string Idle = "5A0000000549";
    private const string OkFrame = "520000000800000000";
    private const string Done = "43000000065800";
    private const string Error = "4500000016534552524F5200433432363031004D780000";
    private static ErrorResponse Failure() => ErrorResponse.Error("42601", "x").Build();

    private sealed class Sink : IMessageOutput
    {
        public readonly List<string> Frames = new();
        public string? FailAt;
        private async ValueTask Record(string value, CancellationToken token)
        {
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            Frames.Add(value);
            if (value == FailAt) throw new IOException();
        }

        public ValueTask WriteAsync(Message message, CancellationToken token)
            => Record(Convert.ToHexString(message.GetBytes()), token);
        public ValueTask FlushAsync(CancellationToken token) => Record("flush", token);
    }

    private sealed class LoginHandler : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(AuthenticationResult.Accept());
    }

    private sealed class SaslLogin : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(request switch
        {
            Startup => AuthenticationResult.Challenge(SASL.Create("X")),
            SASLInitialResponse => AuthenticationResult.Challenge(SASLContinue.Create(new byte[] { 1 })),
            SASLResponse => AuthenticationResult.AcceptSasl(SASLFinal.Create(new byte[] { 2 })),
            _ => throw new AssertionException("Unexpected reply")
        });
    }

    private sealed class Queries : SimpleQueryHandler
    {
        public int Calls;
        public override async ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        {
            Calls++;
            await Task.Yield();
            return query.Payload.Sql switch
            {
                "stream" => QueryResult.Stream(async (output, ct) =>
                {
                    Assert.That(output.Session, Is.SameAs(session));
                    await output.WriteAsync(CommandComplete.Create("X"), ct);
                    return QueryResult.Fail(Failure());
                }),
                "fail" => QueryResult.Fail(Failure()),
                "copy" => QueryResult.CopyIn(),
                "cancel" => throw new OperationCanceledException(token),
                _ => QueryResult.Complete(CommandComplete.Create("X"))
            };
        }
    }

    [Test]
    public async Task StreamingPrecedesOneFailureAndReadiness()
    {
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink, authentication: new LoginHandler(), simple: new Queries());
        await dispatcher.DispatchAsync(Login);
        sink.Frames.Clear();
        await dispatcher.DispatchAsync(Query.Create("stream"));
        Assert.That(sink.Frames, Is.EqualTo(new[] { Done, Error, Idle, "flush" }));

        sink.FailAt = Done;
        sink.Frames.Clear();
        Assert.ThrowsAsync<IOException>(async () => await dispatcher.DispatchAsync(Query.Create("stream")));
        Assert.That(sink.Frames, Is.EqualTo(new[] { Done }));
    }

    private sealed class Extended : ExtendedQueryHandler
    {
        public int Calls;
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
            => new(++Calls switch
            {
                1 => QueryResult.Suspend(),
                2 => QueryResult.Complete(CommandComplete.Create("X")),
                3 => QueryResult.Fail(Failure()),
                _ => QueryResult.CopyOut()
            });
    }

    private sealed class RejectStartup : StartupHandler
    {
        public override ValueTask<ErrorResponse?> StartAsync(SessionContext session, Startup request, CancellationToken token)
            => new(Failure());
    }

    [Test]
    public async Task StartupCanRejectBeforeAuthentication()
    {
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink, new RejectStartup(), new LoginHandler());
        Assert.That(await dispatcher.DispatchAsync(Login), Is.EqualTo(ProtocolAction.Terminate));
        Assert.That(sink.Frames, Is.EqualTo(new[] { Error, "flush" }));
    }

    [Test]
    public void GssAndSspiUseOpaqueReplies()
    {
        using var machine = new ProtocolStateMachine();
        machine.Receive(Login);
        foreach (var challenge in new Message[] { SSPI.Create(), GSSContinue.Create(new byte[] { 0 }) })
        {
            machine.Challenge(challenge);
            Assert.That(machine.ExpectedResponse, Is.EqualTo(AuthenticationResponse.GSSResponse));
            Assert.That(machine.Receive(GSSResponse.Create(new byte[] { 255 })).Action, Is.EqualTo(ProtocolAction.Authenticate));
        }
        Assert.That(machine.AcceptAuthentication().Frames, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task DeniesByDefault()
    {
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink);
        Assert.That(await dispatcher.DispatchAsync(Login), Is.EqualTo(ProtocolAction.Terminate));
        Assert.That(sink.Frames, Is.EqualTo(new[]
        {
            "450000002C53464154414C00433238303030004D41757468656E7469636174696F6E2072657175697265640000", "flush"
        }));
        Assert.That(dispatcher.Session, Is.Null);
    }

    [Test]
    public async Task SaslChallengeSequence()
    {
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink, authentication: new SaslLogin());
        await dispatcher.DispatchAsync(Login);
        Assert.That(dispatcher.ExpectedResponse, Is.EqualTo(AuthenticationResponse.SASLInitialResponse));
        await dispatcher.DispatchAsync(SASLInitialResponse.Create("X"));
        Assert.That(dispatcher.ExpectedResponse, Is.EqualTo(AuthenticationResponse.SASLResponse));
        await dispatcher.DispatchAsync(SASLResponse.Create(Array.Empty<byte>()));
        Assert.That(sink.Frames, Is.EqualTo(new[] { "520000000B0000000A580000", "flush",
            "52000000090000000B01", "flush", "52000000090000000C02", OkFrame, Idle, "flush" }));
    }

    [Test]
    public async Task WrongReplyTerminates()
    {
        using var dispatcher = new MessageDispatcher(new Sink(), authentication: new SaslLogin());
        await dispatcher.DispatchAsync(Login);
        Assert.That(await dispatcher.DispatchAsync(Password.Create("")), Is.EqualTo(ProtocolAction.Terminate));
    }

    [Test]
    public async Task SimpleAndCopyCompleteOnce()
    {
        var sink = new Sink();
        var queries = new Queries();
        using var dispatcher = new MessageDispatcher(sink, authentication: new LoginHandler(), simple: queries);
        await dispatcher.DispatchAsync(Login);
        await dispatcher.DispatchAsync(Query.Create("ok"));
        await dispatcher.DispatchAsync(Query.Create("fail"));
        Assert.That(await dispatcher.DispatchAsync(Query.Create("copy")), Is.EqualTo(ProtocolAction.CopyIn));
        await dispatcher.DispatchAsync(Sync.Create());
        await dispatcher.EndCopyAsync(QueryResult.Complete(CommandComplete.Create("X")));
        Assert.That(await dispatcher.DispatchAsync(Terminate.Create()), Is.EqualTo(ProtocolAction.Terminate));
        Assert.That(queries.Calls, Is.EqualTo(3));
        Assert.That(sink.Frames, Is.EqualTo(new[] { OkFrame, Idle, "flush", Done, Idle, "flush",
            Error, Idle, "flush", Done, Idle, "flush" }));
    }

    [Test]
    public async Task ResumeAndRecoverThroughSync()
    {
        var sink = new Sink();
        var extended = new Extended();
        using var dispatcher = new MessageDispatcher(sink, authentication: new LoginHandler(), extended: extended);
        await dispatcher.DispatchAsync(Login);
        await dispatcher.DispatchAsync(Parse.Sql("x").Build());
        await dispatcher.DispatchAsync(Describe.UnnamedPreparedStatement.Build());
        await dispatcher.DispatchAsync(Bind.UnnamedPortal.Build());
        var portal = dispatcher.Session!.GetPortal("");
        var execute = Execute.Create("", 1);
        await dispatcher.DispatchAsync(execute);
        Assert.That(portal.IsSuspended, Is.True);
        await dispatcher.DispatchAsync(Flush.Create());
        await dispatcher.DispatchAsync(execute);
        Assert.That(dispatcher.Session.GetPortal(""), Is.SameAs(portal));
        Assert.That(portal.IsSuspended, Is.False);
        await dispatcher.DispatchAsync(execute);
        await dispatcher.DispatchAsync(execute);
        await dispatcher.DispatchAsync(Flush.Create());
        Assert.That(extended.Calls, Is.EqualTo(3));
        await dispatcher.DispatchAsync(Sync.Create());
        await dispatcher.DispatchAsync(Bind.UnnamedPortal.Build());
        Assert.That(await dispatcher.DispatchAsync(execute), Is.EqualTo(ProtocolAction.CopyOut));
        await dispatcher.EndCopyAsync(QueryResult.Complete(CommandComplete.Create("X")));
        await dispatcher.DispatchAsync(Close.UnnamedPortal.Build());
        await dispatcher.DispatchAsync(Sync.Create());
        Assert.That(sink.Frames, Is.EqualTo(new[] { OkFrame, Idle, "flush", "3100000004", "74000000060000",
            "6E00000004", "3200000004", "7300000004", "flush", Done, Error, "flush", Idle, "flush",
            "3200000004", Done, "3300000004", Idle, "flush" }));
    }

    [TestCase(Done)]
    [TestCase("flush")]
    public async Task OutputFailureStopsConnection(string failure)
    {
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink, authentication: new LoginHandler(), simple: new Queries());
        await dispatcher.DispatchAsync(Login);
        sink.Frames.Clear();
        sink.FailAt = failure;
        Assert.ThrowsAsync<IOException>(async () => await dispatcher.DispatchAsync(Query.Create("ok")));
        Assert.That(sink.Frames, Is.EqualTo(failure == Done ? new[] { Done } : new[] { Done, Idle, "flush" }));
        Assert.That(dispatcher.Session, Is.Null);
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await dispatcher.DispatchAsync(Login));
    }

    [Test]
    public async Task CancellationBeforeAndDuringHook()
    {
        var sink = new Sink();
        var queries = new Queries();
        using var dispatcher = new MessageDispatcher(sink, authentication: new LoginHandler(), simple: queries);
        await dispatcher.DispatchAsync(Login);
        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await dispatcher.DispatchAsync(Query.Create("ok"), new CancellationToken(true)));
        Assert.That(queries.Calls, Is.Zero);
        Assert.ThrowsAsync<OperationCanceledException>(async () => await dispatcher.DispatchAsync(Query.Create("cancel")));
        Assert.That(dispatcher.Session, Is.Null);
        Assert.That(sink.Frames, Has.Count.EqualTo(3));
    }
}

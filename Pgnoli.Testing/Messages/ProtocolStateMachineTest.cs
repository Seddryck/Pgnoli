using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using static Pgnoli.Messages.ProtocolAction;
using Close = Pgnoli.Messages.Frontend.Query.Close;
using Describe = Pgnoli.Messages.Frontend.Query.Describe;
using Flush = Pgnoli.Messages.Frontend.Query.Flush;

namespace Pgnoli.Testing.Messages;

public class ProtocolStateMachineTest
{
    private static void Check(ProtocolTransition step, ProtocolAction action, params string[] frames)
    {
        Assert.That(step.Action, Is.EqualTo(action));
        Assert.That(step.Frames.Select(m => Convert.ToHexString(m.GetBytes())), Is.EqualTo(frames));
    }

    private const string Idle = "5A0000000549";
    private const string Error = "4500000016534552524F5200433432363031004D780000";
    private static ErrorResponse Failure() => ErrorResponse.Error("42601", "x").Build();

    private static ProtocolStateMachine Open()
    {
        var machine = new ProtocolStateMachine();
        Check(machine.Receive(Startup.Message("u", "d").Build()), Authenticate);
        Check(machine.Succeed(), Write, "520000000800000000", Idle);
        return machine;
    }

    [Test]
    public void NegotiationAndRepeatedChallengesUseOneSession()
    {
        using var machine = new ProtocolStateMachine();
        Check(machine.Receive(SslRequest.Create()), NegotiateSsl);
        Check(machine.Succeed(), Ignore);
        Assert.That(machine.Session, Is.Null);
        Check(machine.Receive(Startup.Message("u", "d").Build()), Authenticate);
        var session = machine.Session;
        for (int i = 0; i < 2; i++)
        {
            Check(machine.Challenge(CleartextPassword.Create()), Write, "520000000800000003");
            Check(machine.Receive(Password.Create(string.Empty)), Authenticate);
        }
        Check(machine.Succeed(), Write, "520000000800000000", Idle);
        Assert.That(machine.Session, Is.SameAs(session));
        Assert.Throws<InvalidOperationException>(() => machine.Succeed());
        Check(machine.Receive(Pgnoli.Messages.Frontend.Handshake.Terminate.Create()), ProtocolAction.Terminate);
        Assert.Throws<ObjectDisposedException>(() => session!.Ready());
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void RejectsQueryBeforeLogin(int stage)
    {
        using var machine = new ProtocolStateMachine();
        if (stage > 0) machine.Receive(Startup.Message("u", "d").Build());
        if (stage == 1)
        {
            Assert.Throws<InvalidOperationException>(() => machine.Receive(Query.Create("x")));
            Assert.That(machine.Fail(Failure()).Action, Is.EqualTo(ProtocolAction.Terminate));
        }
        else
        {
            if (stage == 2) machine.Challenge(CleartextPassword.Create());
            var result = machine.Receive(Query.Create("x"));
            Assert.That(result.Action, Is.EqualTo(ProtocolAction.Terminate));
            Assert.That(((ErrorResponse)result.Frames.Single()).Payload.SqlState, Is.EqualTo("08P01"));
        }
        Assert.Throws<ObjectDisposedException>(() => machine.Receive(Sync.Create()));
    }

    private static void BindOne(ProtocolStateMachine machine)
    {
        Check(machine.Receive(Parse.Sql("select 1").Named("s").Build()), ParseStatement);
        Check(machine.Prepared(new[] { FieldDescription.Int("n", EncodingFormat.Text) }), Write, "3100000004");
        Check(machine.Receive(Bind.Portal("p", "s").Build()), BindParameters);
        Check(machine.Succeed(), Write, "3200000004");
    }

    [Test]
    public void ResumeThenCloseBeforeSync()
    {
        using var machine = Open();
        BindOne(machine);
        var portal = machine.Session!.GetPortal("p");
        Check(machine.Receive(Describe.Portal("p").Build()), ProtocolAction.Describe);
        Check(machine.Succeed(), Ignore);
        Check(machine.Receive(Execute.Create("p", 1)), ExecutePortal);
        Check(machine.Suspend(), Write, "7300000004");
        Assert.That(portal.IsSuspended, Is.True);
        Check(machine.Receive(Flush.Create()), ProtocolAction.Flush);
        Check(machine.Receive(Execute.Create("p", 0)), ExecutePortal);
        Assert.That(portal.IsSuspended, Is.False);
        Check(machine.Succeed(), Ignore);
        Check(machine.Receive(Close.Portal("p").Build()), ProtocolAction.Close);
        Check(machine.Succeed(), Write, "3300000004");
        Assert.Throws<KeyNotFoundException>(() => machine.Session.GetPortal("p"));
        Check(machine.Receive(Sync.Create()), Write, Idle);
    }

    [TestCase(TransactionStatus.Idle, Idle)]
    [TestCase(TransactionStatus.InTransaction, "5A0000000554")]
    [TestCase(TransactionStatus.FailedTransaction, "5A0000000545")]
    public void DiscardPipelineUntilSync(TransactionStatus status, string ready)
    {
        using var machine = Open();
        Check(machine.Receive(Parse.Sql("x").Build()), ParseStatement);
        machine.Session!.ReportTransaction(status);
        Check(machine.Fail(Failure()), Write, Error);
        foreach (var request in new Message[] { Bind.UnnamedPortal.Build(), Execute.Create("", 0),
                     Flush.Create(), Query.Create("x"), Parse.Sql("x").Build() })
            Check(machine.Receive(request), Ignore);
        Check(machine.Receive(Sync.Create()), Write, ready);
        Assert.That(machine.Session.Status, Is.EqualTo(status));
        Check(machine.Receive(Query.Create("x")), ExecuteQuery);
        Check(machine.Fail(Failure()), Write, Error, ready);
        Assert.Throws<InvalidOperationException>(() => machine.Succeed());
    }

    [TestCase(CopyIn, true, true)]
    [TestCase(CopyIn, false, false)]
    [TestCase(CopyOut, true, false)]
    [TestCase(CopyOut, false, true)]
    public void CopyReturnsToOrigin(ProtocolAction direction, bool simple, bool success)
    {
        using var machine = Open();
        if (!simple) BindOne(machine);
        var work = simple ? ExecuteQuery : ExecutePortal;
        Check(machine.Receive(simple ? Query.Create("copy") : Execute.Create("p", 0)), work);
        Check(machine.BeginCopy(direction), direction);
        if (direction == CopyIn)
            Check(machine.Receive(Sync.Create()), Ignore);
        Assert.Throws<InvalidOperationException>(() => machine.Succeed());
        if (success)
        {
            Check(machine.EndCopy(), work);
            if (simple) Check(machine.Succeed(), Write, Idle);
            else Check(machine.Succeed(), Ignore);
        }
        else if (simple) Check(machine.Fail(Failure()), Write, Error, Idle);
        else Check(machine.Fail(Failure()), Write, Error);
        if (!simple) Check(machine.Receive(Sync.Create()), Write, Idle);
    }

    [Test]
    public void ConcurrentConnectionsKeepSeparatePortalsAndRecovery()
    {
        Parallel.For(0, 12, i =>
        {
            using var machine = Open();
            BindOne(machine);
            machine.Receive(Execute.Create("p", 0));
            if (i % 2 == 0) machine.Fail(Failure());
            else machine.Succeed();
            Assert.That(machine.Session!.AwaitingSync, Is.EqualTo(i % 2 == 0));
            Check(machine.Receive(Sync.Create()), Write, Idle);
        });
    }

    [TestCase("bind", "26000")]
    [TestCase("execute", "34000")]
    [TestCase("describe", "34000")]
    [TestCase("duplicate", "42P05")]
    public void InvalidTargetsRecoverOnce(string operation, string code)
    {
        using var machine = Open();
        BindOne(machine);
        var step = operation switch
        {
            "bind" => machine.Receive(Bind.Portal("q", "missing").Build()),
            "execute" => machine.Receive(Execute.Create("missing", 0)),
            "describe" => machine.Receive(Describe.Portal("missing").Build()),
            _ => machine.Receive(Parse.Sql("x").Named("s").Build())
        };
        if (operation == "duplicate") step = machine.Succeed();
        Assert.That(((ErrorResponse)step.Frames.Single()).Payload.SqlState, Is.EqualTo(code));
        Check(machine.Receive(Execute.Create("p", 0)), Ignore);
        Check(machine.Receive(Sync.Create()), Write, Idle);
    }

    [Test]
    public void DisconnectDuringCopyReleasesSession()
    {
        using var machine = Open();
        var session = machine.Session!;
        machine.Receive(Query.Create("copy"));
        machine.BeginCopy(CopyIn);
        machine.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.Ready());
        Assert.Throws<InvalidOperationException>(() => machine.EndCopy());
    }
}

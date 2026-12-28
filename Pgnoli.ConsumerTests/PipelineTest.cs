using System.Buffers;
using System.IO.Pipelines;
using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Server;

namespace Pgnoli.ConsumerTests;

public class PipelineTest
{
    private const string Startup = "0000001B0003000075736572007500646174616261736500640000";
    private const string LoginReply = "520000000800000000" + Idle;
    private const string Sync = "5300000004", Flush = "4800000004", Terminate = "5800000004";
    private const string Idle = "5A0000000549", Active = "5A0000000554", Failed = "5A0000000545";
    // Fixture commands are A, C and D for success, B for BEGIN, R for ROLLBACK and X for error.
    private const string Prepared = "31000000043200000004";
    private const string Error = Prepared + "4500000016534552524F5200433232303132004D780000";

    // Unnamed Parse with a one-byte fixture command, Bind with no parameters, unlimited Execute.
    private static string Command(char command) => $"500000000900{(byte)command:X2}000000" +
        "420000000C0000000000000000" + "45000000090000000000";
    private static string Success(char command) => Prepared + $"4300000006{(byte)command:X2}00";

    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(AuthenticationResult.Accept());
    }

    private sealed class Commands : ExtendedQueryHandler
    {
        public List<string> Calls { get; } = new();

        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
        {
            var command = session.GetPortal(execute.Payload.Name).Statement.Parse.Sql;
            Calls.Add(command);
            switch (command)
            {
                case "B": session.ReportTransaction(TransactionStatus.InTransaction); break;
                case "R": session.ReportTransaction(TransactionStatus.Idle); break;
                case "X":
                    if (session.Status == TransactionStatus.InTransaction)
                        session.ReportTransaction(TransactionStatus.FailedTransaction);
                    return new(QueryResult.Fail(ErrorResponse.Error("22012", "x").Build()));
            }
            return new(QueryResult.Complete(CommandComplete.Create(command)));
        }
    }

    [Test]
    public Task ThreeCommandsShareOneSync()
        => Verify("ACD", (Command('A') + Command('C') + Command('D') + Sync,
            Success('A') + Success('C') + Success('D') + Idle));

    [Test]
    public Task ErrorSkipsThirdCommandAndResumesQueuedGroup()
        => Verify("AXD", (Command('A') + Command('X') + Command('C') + Sync + Command('D') + Sync,
            Success('A') + Error + Idle + Success('D') + Idle));

    [Test]
    public Task SyncPreservesFailedTransactionUntilRollback()
        => Verify("BXR", (Command('B') + Sync + Command('X') + Sync + Sync + Command('R') + Sync,
            Success('B') + Active + Error + Failed + Failed + Success('R') + Idle));

    [Test]
    public Task FlushMakesOutputReadableWithoutReadiness()
        => Verify("AC", (Command('A') + Flush, Success('A')), (Command('C') + Sync, Success('C') + Idle));

    [Test]
    public Task FlushAfterErrorDoesNotWaitForSync()
        => Verify("AXD", (Command('A') + Command('X') + Flush, Success('A') + Error),
            (Command('C') + Sync + Command('D') + Sync, Idle + Success('D') + Idle));

    private static async Task Verify(string executed, params (string Input, string Expected)[] exchanges)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var input = new Pipe();
        var output = new Pipe();
        var commands = new Commands();
        var dispatcher = new MessageDispatcher(new BackendMessageWriter(output.Writer),
            authentication: new Login(), extended: commands);
        var server = PgConnection.RunAsync(new FrontendMessageReader(input.Reader), dispatcher, timeout.Token);
        try
        {
            foreach (var (request, expected) in exchanges.Prepend((Startup, LoginReply)))
            {
                await input.Writer.WriteAsync(Convert.FromHexString(request), timeout.Token);
                var actual = new List<byte>();
                while (actual.Count < expected.Length / 2)
                {
                    var reply = await output.Reader.ReadAsync(timeout.Token);
                    actual.AddRange(reply.Buffer.ToArray());
                    output.Reader.AdvanceTo(reply.Buffer.End);
                }
                Assert.That(Convert.ToHexString(actual.ToArray()), Is.EqualTo(expected));
            }
            await input.Writer.WriteAsync(Convert.FromHexString(Terminate), timeout.Token);
            await server;
            Assert.That(string.Concat(commands.Calls), Is.EqualTo(executed));
            Assert.That(output.Reader.TryRead(out _), Is.False);
        }
        finally
        {
            timeout.Cancel();
            try { await server; }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
            await input.Writer.CompleteAsync();
            await input.Reader.CompleteAsync();
            await output.Writer.CompleteAsync();
            await output.Reader.CompleteAsync();
        }
    }
}

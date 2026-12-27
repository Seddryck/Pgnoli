using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.ConsumerTests;

public class ProtocolTest
{
    [Test]
    public void OneReadyPerQueryEvenAfterFailure()
    {
        // sample:protocol
        using var protocol = new ProtocolStateMachine();
        var output = new List<byte[]>();
        void Send(Message frame) => output.Add(frame.GetBytes());
        void Deliver(ProtocolTransition step)
        {
            foreach (var frame in step.Frames)
                Send(frame);
        }

        // Trusted in-memory fixture only.
        var login = protocol.Receive(Startup.Message("u", "d").Build());
        if (login.Action != ProtocolAction.Authenticate)
            throw new InvalidOperationException();
        Deliver(protocol.Succeed());

        void Run(Query query)
        {
            var step = protocol.Receive(query);
            if (step.Action != ProtocolAction.ExecuteQuery)
                throw new InvalidOperationException();

            // This fixture accepts only two literal command strings.
            if (query.Payload.Sql is not ("BEGIN; COMMIT" or "BEGIN; SELECT 1/0; COMMIT"))
                throw new InvalidDataException();
            Send(CommandComplete.Create("BEGIN"));
            protocol.Session!.ReportTransaction(TransactionStatus.InTransaction);
            if (query.Payload.Sql == "BEGIN; SELECT 1/0; COMMIT")
            {
                protocol.Session.ReportTransaction(TransactionStatus.FailedTransaction);
                Deliver(protocol.Fail(ErrorResponse.Error("22012", "Division by zero").Build()));
                return;
            }
            Send(CommandComplete.Create("COMMIT"));
            protocol.Session.ReportTransaction(TransactionStatus.Idle);
            Deliver(protocol.Succeed());
        }

        Run(Query.Create("BEGIN; COMMIT"));
        Run(Query.Create("BEGIN; SELECT 1/0; COMMIT"));
        // end-sample
        Assert.That(output.Select(b => (char)b[0]), Is.EqualTo("RZCCZCEZ".ToCharArray()));
        Assert.That(output[^1], Is.EqualTo(Convert.FromHexString("5A0000000545")));
    }
}

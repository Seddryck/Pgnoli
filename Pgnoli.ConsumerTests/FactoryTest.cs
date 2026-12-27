using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.ConsumerTests;

public class FactoryTest
{
    [Test]
    public void DirectFactoriesPreserveBuilderBytes()
    {
        Check(Flush.Create(), Flush.Message.Build());
        Check(EmptyQueryResponse.Create(), EmptyQueryResponse.Message.Build());
        Check(NoData.Create(), NoData.Message.Build());
        Check(PortalSuspended.Create(), PortalSuspended.Message.Build());
        Check(Sync.Create(), Sync.Message.Build());
        Check(Terminate.Create(), Terminate.Message.Build());
        Check(ParseComplete.Create(), ParseComplete.Message.Build());
        Check(BindComplete.Create(), BindComplete.Message.Build());
        Check(CloseComplete.Create(), CloseComplete.Message.Build());
        Check(CommandComplete.Create("SELECT", 2), CommandComplete.Select(2).Build());
        Check(Query.Create("SELECT 1"), Query.Message("SELECT 1").Build());
        Check(Execute.Create("p", 2), Execute.Portal("p", 2).Build());
        Check(Describe.Create(PortalType.Portal, "p"), Describe.Portal("p").Build());
        Check(Close.Create(PortalType.PreparedStatement, "s"), Close.PreparedStatement("s").Build());
        Check(Ok.Create(), Ok.Message.Build());
        Check(CleartextPassword.Create(), CleartextPassword.Message.Build());
        Check(Password.Create(string.Empty), Password.Message(string.Empty).Build());
        Check(MD5Password.Create(new byte[4]), MD5Password.Message(new byte[4]).Build());
        Check(SslRequest.Create(), SslRequest.Message.Build());
        Check(BackendKeyData.Create(1, 2), BackendKeyData.Message(1, 2).Build());
        Check(ParameterStatus.Create("k", "v"), ParameterStatus.Status("k", "v").Build());
        Check(ReadyForQuery.Create('I'), ReadyForQuery.Idle.Build());
        Check(ReadyForQuery.Create('T'), ReadyForQuery.TransactionBlock.Build());
        Check(ReadyForQuery.Create('E'), ReadyForQuery.FailedTransactionBlock.Build());
    }

    private static void Check<T>(T direct, T legacy) where T : Message
    {
        var expected = legacy.GetBytes();
        Assert.That(direct.GetBytes(), Is.EqualTo(expected), typeof(T).Name);
        Assert.That(direct, Is.Not.SameAs(legacy));
        Array.Clear(direct.GetBytes());
        Assert.That(direct.GetBytes(), Is.EqualTo(expected));
        Assert.That(legacy.GetBytes(), Is.EqualTo(expected));
    }

    [Test]
    public void OptionalAndRepeatedFieldsRemainFluent()
    {
        Assert.That(Bind.UnnamedPortal.WithAllResultsAsBinary().Build().Payload.ResultsFormat.GetAll(),
            Is.EqualTo(new[] { EncodingFormat.Binary }));
        Assert.That(Startup.Message("u", "db").WithOption("k", "v").Build().Payload.Options["k"], Is.EqualTo("v"));
        Assert.That(RowDescription.Message.With<int>("a", EncodingFormat.Text)
            .With<int>("b", EncodingFormat.Binary).Build().Payload.Fields, Has.Count.EqualTo(2));
    }
}

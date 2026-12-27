using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Types;

namespace Pgnoli.Testing.Messages;

public class SessionContextTest
{
    private static SessionContext Open(string style = "ISO, YMD")
        => new(Startup.Message("u", "db").WithOption("datestyle", style).Build());

    private static readonly FieldDescription[] Columns = { FieldDescription.Int("n", EncodingFormat.Text) };

    [Test]
    public void NegotiatedSettingsKeepOriginalOptionsAndRegistry()
    {
        var registry = new PgTypeRegistry();
        using var session = new SessionContext(Startup.Message("3.2", "u", "d")
            .WithOption("client_encoding", "utf-8").WithOption("DateStyle", "German").Build(), 0, registry);
        Assert.That(session.ProtocolVersion, Is.EqualTo(new Version(3, 0)));
        Assert.That(session.ClientEncoding, Is.EqualTo("UTF8"));
        Assert.That(session.DateStyle, Is.EqualTo("German"));
        session.SetDateStyle("ISO");
        Assert.That(session.StartupParameters["DateStyle"], Is.EqualTo("German"));
        Assert.That(session.TypeHandlerFactory.Registry, Is.SameAs(registry));
        Assert.Throws<NotSupportedException>(() => session.SetDateStyle("ISO, YMD, extra"));
        Assert.That(session.DateStyle, Is.EqualTo("ISO"));
    }

    [TestCase("client_encoding", "LATIN1")]
    [TestCase("DateStyle", "unknown")]
    [TestCase("IntervalStyle", "iso_8601")]
    public void UnsupportedSettingsFailExplicitly(string key, string value)
        => Assert.Throws<NotSupportedException>(() =>
            new SessionContext(Startup.Message("u", "d").WithOption(key, value).Build()));

    [Test]
    public void ConcurrentConnectionsOwnIndependentNamesAndSettings()
    {
        using var a = Open();
        using var b = Open("German");
        void Setup(SessionContext connection, string sql)
        {
            connection.Prepare(Parse.Sql(sql).Named("s").Build(), Columns);
            connection.BindPortal(Bind.Portal("p", "s").Build());
        }
        Parallel.Invoke(() => Setup(a, "select 1"), () => Setup(b, "select 2"));
        Assert.That(a.Registry, Is.Not.SameAs(b.Registry));
        a.SetDateStyle("ISO, MDY");
        a.Close(Close.PreparedStatement("s").Build());
        a.Dispose();
        Assert.Throws<ObjectDisposedException>(() => _ = a.StartupParameters);
        Assert.That(b.GetPortal("p").Statement.Parse.Sql, Is.EqualTo("select 2"));
        Assert.That(b.DateStyle, Is.EqualTo("German"));
        Assert.Throws<ObjectDisposedException>(() => a.GetStatement("s"));
        Assert.Throws<ObjectDisposedException>(() => a.GetPortal("p"));
        Assert.Throws<ObjectDisposedException>(() => a.Ready());
        Assert.Throws<ObjectDisposedException>(() => a.UseRows(Columns));
    }

    [Test]
    public void UnnamedObjectsHaveIndependentLifetimes()
    {
        using var session = Open();
        var first = session.Prepare(Parse.Sql("first").Build(), Columns);
        var original = session.BindPortal(Bind.UnnamedPortal.Build());
        session.Prepare(Parse.Sql("second").Build(), Columns);
        Assert.That(session.GetPortal("").Statement, Is.SameAs(first));
        var next = session.BindPortal(Bind.UnnamedPortal.WithAllResultsAsBinary().Build());
        Assert.That(next, Is.Not.SameAs(original));
        Assert.That(next.Statement.Parse.Sql, Is.EqualTo("second"));
        session.Prepare(Parse.Sql("named").Named("s").Build(), Columns);
        session.BindPortal(Bind.Portal("p", "s").Build());
        session.BeginSimpleQuery();
        Assert.Throws<KeyNotFoundException>(() => session.GetStatement(""));
        Assert.Throws<KeyNotFoundException>(() => session.GetPortal(""));
        Assert.That(session.GetPortal("p").Statement, Is.SameAs(session.GetStatement("s")));
    }

    [Test]
    public void DuplicateNamesAndUnknownReferencesPreserveExistingObjects()
    {
        using var session = Open();
        var parse = Parse.Sql("select 1").Named("s").Build();
        var bind = Bind.Portal("p", "s").Build();
        session.Prepare(parse, Columns);
        var portal = session.BindPortal(bind);
        Assert.Throws<InvalidOperationException>(() => session.Prepare(parse, Columns));
        Assert.Throws<InvalidOperationException>(() => session.BindPortal(bind));
        Assert.Throws<KeyNotFoundException>(() => session.BindPortal(Bind.Portal("", "missing").Build()));
        Assert.Throws<KeyNotFoundException>(() => session.BeginExecute("missing"));
        Assert.That(session.GetPortal("p"), Is.SameAs(portal));
        session.Close(Close.Portal("p").Build());
        session.Close(Close.Portal("p").Build());
        session.BindPortal(bind);
        session.BindPortal(Bind.Portal("", "s").Build());
        session.Close(Close.PreparedStatement("s").Build());
        session.Close(Close.PreparedStatement("s").Build());
        Assert.Throws<KeyNotFoundException>(() => session.GetPortal(""));
        Assert.Throws<KeyNotFoundException>(() => session.GetPortal("p"));
        Assert.Throws<KeyNotFoundException>(() => session.GetStatement("s"));
    }

    [Test]
    public void BindingOwnsParameterBytesAndExpandsResultFormats()
    {
        using var session = Open();
        var bytes = Convert.FromHexString("42000000180000000100010001000000040000002A00010000");
        var bind = (Bind)new FrontendParser().Parse(bytes, 0, out _);
        session.Prepare(Parse.Sql("select $1").Build(), Columns, new[] { 23 });
        var portal = session.BindPortal(bind);
        Array.Clear(bytes);
        Array.Clear(portal.Binding.Parameters.Single().Value!);
        Assert.That(portal.Binding.Parameters.Single().Value, Is.EqualTo(new byte[] { 0, 0, 0, 42 }));
        Assert.That(portal.Binding.Parameters.Single().EncodingFormat, Is.EqualTo(EncodingFormat.Binary));
        Assert.That(portal.Statement.ParameterTypes.Single(), Is.EqualTo(23));
        Assert.That(portal.Fields.Single().FormatCode, Is.EqualTo(EncodingFormat.Text));
        Assert.Throws<ArgumentException>(() => session.BindPortal(Bind.UnnamedPortal.Build()));
        Assert.Throws<ArgumentException>(() => session.BindPortal(Bind.UnnamedPortal
            .WithParameter(EncodingFormat.Text, null).WithResultFormat(EncodingFormat.Text)
            .WithResultFormat(EncodingFormat.Binary).Build()));
        Assert.That(session.GetPortal(""), Is.SameAs(portal));
    }

    [Test]
    public void PortalFormatsAreIndependentOfStatementAndOtherPortals()
    {
        using var session = Open();
        var columns = new[] { Columns[0], FieldDescription.Date("day", EncodingFormat.Binary) };
        var statement = session.Prepare(Parse.Sql("select 1, current_date").Build(), columns);
        columns[0] = default;
        var shared = session.BindPortal(Bind.Portal("all", "").WithAllResultsAsBinary().Build());
        var mixed = session.BindPortal(Bind.Portal("mixed", "").WithResultFormat(EncodingFormat.Binary)
            .WithResultFormat(EncodingFormat.Text).Build());
        Assert.That(statement.Fields[0].Name, Is.EqualTo("n"));
        Assert.That(statement.Fields.All(f => f.FormatCode == EncodingFormat.Text), Is.True);
        Assert.That(shared.Fields.All(f => f.FormatCode == EncodingFormat.Binary), Is.True);
        Assert.That(mixed.Fields.Select(f => f.FormatCode),
            Is.EqualTo(new[] { EncodingFormat.Binary, EncodingFormat.Text }));
        Assert.Throws<NotSupportedException>(() =>
            session.BindPortal(Bind.UnnamedPortal.WithResultFormat((EncodingFormat)2).Build()));
    }

    [Test]
    public void SyncEndsImplicitTransactionsButPreservesExplicitOnes()
    {
        using var session = Open();
        session.Prepare(Parse.Sql("select 1").Build(), Columns);
        session.BindPortal(Bind.UnnamedPortal.Build());
        session.Sync();
        Assert.Throws<KeyNotFoundException>(() => session.GetPortal(""));
        session.ReportTransaction(TransactionStatus.InTransaction);
        var portal = session.BindPortal(Bind.UnnamedPortal.Build());
        session.BeginExecute("");
        session.SuspendPortal("");
        session.Sync();
        Assert.That(session.GetPortal("").IsSuspended, Is.True);
        Assert.That(session.BeginExecute(""), Is.SameAs(portal));
        Assert.That(portal.IsSuspended, Is.False);
        session.ReportTransaction(TransactionStatus.Idle);
        Assert.Throws<KeyNotFoundException>(() => session.GetPortal(""));
        Assert.That(session.GetStatement(""), Is.SameAs(portal.Statement));
    }

    [Test]
    public void RecoveryAndRollbackAreSeparate()
    {
        using var session = Open();
        void Ready(string hex) => Assert.That(session.Ready().GetBytes(), Is.EqualTo(Convert.FromHexString(hex)));
        Ready("5A0000000549");
        session.ReportTransaction(TransactionStatus.InTransaction);
        Ready("5A0000000554");
        session.ReportExtendedError();
        session.ReportTransaction(TransactionStatus.FailedTransaction);
        Assert.That(session.AwaitingSync, Is.True);
        Assert.Throws<InvalidOperationException>(() => session.BeginSimpleQuery());
        Assert.Throws<InvalidOperationException>(() => session.Ready());
        session.Sync();
        Ready("5A0000000545");
        session.BeginSimpleQuery(); // ROLLBACK
        session.ReportTransaction(TransactionStatus.Idle);
        Ready("5A0000000549");
        session.BeginSimpleQuery();
        Assert.That(session.UseRows(Columns).Build(42).GetBytes(),
            Is.EqualTo(Convert.FromHexString("440000000C0001000000023432")));
        session.ReportExtendedError();
        session.Sync();
        Ready("5A0000000549");
    }

    [Test]
    public void SchemaFormatAndDateStyleRefreshBothRowDirections()
    {
        using var session = Open();
        var parser = new BackendParser(session);
        var schema = new[] { FieldDescription.Date("day", EncodingFormat.Text) };
        var first = session.UseRows(schema);
        var day = new DateOnly(2024, 3, 12);
        void Check(DataRowSerializer rows, object value, string hex)
        {
            var bytes = Convert.FromHexString(hex);
            Assert.That(rows.Build(value).GetBytes(), Is.EqualTo(bytes));
            Assert.That(((DataRow)parser.Parse(bytes)).Payload.Values.Single(), Is.EqualTo(value));
        }
        Check(first, day, "440000001400010000000A323032342D30332D3132");
        session.SetDateStyle("German");
        Check(session.UseRows(schema), day, "440000001400010000000A31322E30332E32303234");
        var text = session.UseRows(Columns);
        Check(text, 42, "440000000C0001000000023432");
        Assert.That(session.UseRows(Columns), Is.SameAs(text));
        session.Prepare(Parse.Sql("select 42").Build(), Columns);
        var portal = session.BindPortal(Bind.UnnamedPortal.WithAllResultsAsBinary().Build());
        Check(session.UseRows(portal.Fields), 42, "440000000E0001000000040000002A");
    }
}

using F = Pgnoli.Messages.Frontend.Copy;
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

    private sealed class CopyHandler : SimpleQueryHandler
    {
        public QueryResult Result = null!;
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
            => new(Result);
    }

    [Test]
    public async Task ImportSkipsEmptyFramesAndPreservesSplitUtf8()
    {
        var output = new Output();
        var frames = new Queue<Message>(new Message[]
        {
            F.CopyData.Create(new byte[] { 1, 0xC3 }), F.CopyData.Create(default), F.CopyData.Create(default),
            Flush.Create(), Sync.Create(), F.CopyData.Create(new byte[] { 0xA9 }), F.CopyDone.Create(), Sync.Create()
        });
        var format = new CopyFormat(EncodingFormat.Text, EncodingFormat.Text);
        CopyInStream? captured = null;
        var result = CopyInStream.Import(format, ct => new(frames.Dequeue()), async (stream, token) =>
        {
            captured = stream;
            Assert.That(stream.Format, Is.SameAs(format));
            Assert.That(stream.CanRead, Is.True);
            Assert.That(stream.CanSeek || stream.CanWrite, Is.False);
            Assert.Throws<NotSupportedException>(() => stream.WriteByte(1));
            Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
            Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
            Assert.That(output.Trace, Is.EqualTo(new[] { "47000000090000010000", "flush" }));
            var bytes = new byte[8];
            Assert.That(await stream.ReadAsync(Memory<byte>.Empty, token), Is.Zero);
            Assert.That(await stream.ReadAsync(bytes, 0, 1, token), Is.EqualTo(1));
            Assert.That(frames.Count, Is.EqualTo(7));
            Assert.That(await stream.ReadAsync(bytes.AsMemory(1), token), Is.EqualTo(1));
            Assert.That(await stream.ReadAsync(bytes.AsMemory(2), token), Is.EqualTo(1));
            Assert.That(Convert.ToHexString(bytes, 0, 3), Is.EqualTo("01C3A9"));
            Assert.That(await stream.ReadAsync(bytes, token), Is.Zero);
            Assert.That(stream.ReadByte(), Is.EqualTo(-1));
            return 7;
        });
        using var dispatcher = new MessageDispatcher(output, authentication: new TestLogin(), simple: new CopyHandler { Result = result });
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        output.Trace.Clear();
        await dispatcher.DispatchAsync(Query.Create("COPY t FROM STDIN"));
        Assert.That(output.Trace, Is.EqualTo(new[]
        {
            "47000000090000010000", "flush", "430000000B434F5059203700", "5A0000000549", "flush"
        }));
        Assert.That(frames.Count, Is.EqualTo(1));
        Assert.That(captured!.CanRead, Is.False);
        Assert.Throws<ObjectDisposedException>(() => captured.ReadByte());
    }

    private sealed class ShortSource : Stream
    {
        private int remaining;
        public ShortSource(int length) => remaining = length;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (remaining == 0 || count == 0) return 0;
            buffer[offset] = (byte)remaining--;
            return 1;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // sample:copy-out
    public static QueryResult ExportCsv(Stream source, ulong rows)
    {
        var format = new CopyFormat(EncodingFormat.Text, EncodingFormat.Text, EncodingFormat.Text);
        return CopyOutStream.Export(format, async (destination, token) =>
        {
            await source.CopyToAsync(destination, token);
            return rows;
        });
    }
    // end-sample

    [Test]
    public async Task CopyCsvLeavesSourceOpen()
    {
        using var source = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("1,a\r\n2,b\r\n"));
        var output = new Output();
        var export = new CopyHandler { Result = ExportCsv(source, 2) };
        using var dispatcher = new MessageDispatcher(output, authentication: new TestLogin(), simple: export);
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        output.Trace.Clear();
        await dispatcher.DispatchAsync(Query.Create("COPY t TO STDOUT WITH (FORMAT CSV)"));
        Assert.That(source.CanRead, Is.True);
        Assert.That(output.Trace, Is.EqualTo(new[]
        {
            "480000000B00000200000000", "640000000E312C610D0A322C620D0A", "6300000004",
            "430000000B434F5059203200", "5A0000000549", "flush"
        }));
    }

    [TestCase(0)]
    [TestCase(4)]
    [TestCase(5)]
    public async Task CopyToPreservesShortReads(int length)
    {
        var output = new Output();
        var format = new CopyFormat(EncodingFormat.Binary, EncodingFormat.Binary);
        CopyOutStream? captured = null;
        var export = new CopyHandler
        {
            Result = CopyOutStream.Export(format, async (stream, token) =>
            {
                captured = stream;
                Assert.That(stream.Format, Is.SameAs(format));
                Assert.That(stream.CanRead || stream.CanSeek, Is.False);
                Assert.That(stream.CanWrite, Is.True);
                Assert.Throws<NotSupportedException>(() => stream.ReadByte());
                Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
                Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
                using var source = new ShortSource(length);
                await source.CopyToAsync(stream, token);
                return 0;
            }, 2)
        };
        using var dispatcher = new MessageDispatcher(output, authentication: new TestLogin(), simple: export);
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        output.Trace.Clear();
        await dispatcher.DispatchAsync(Query.Create("COPY t TO STDOUT"));
        var expected = new List<string> { "48000000090100010001" };
        if (length == 4) expected.AddRange(new[] { "64000000060403", "64000000060201" });
        if (length == 5) expected.AddRange(new[] { "64000000060504", "64000000060302", "640000000501" });
        expected.AddRange(new[] { "6300000004", "430000000B434F5059203000", "5A0000000549", "flush" });
        Assert.That(output.Trace, Is.EqualTo(expected));
        Assert.That(captured!.CanWrite, Is.False);
        Assert.Throws<ObjectDisposedException>(() => captured.WriteByte(1));
    }

    [Test]
    public async Task CopyDisposalAbortsWithoutClosingConnection()
    {
        var output = new Output();
        var export = new CopyHandler
        {
            Result = CopyOutStream.Export(new CopyFormat(EncodingFormat.Text), async (stream, token) =>
            {
                Assert.That(stream.PayloadSize, Is.EqualTo(65536));
                await stream.WriteAsync(new byte[] { 1 }, token);
                await stream.FlushAsync(token);
                await stream.DisposeAsync();
                return 1;
            })
        };
        using var dispatcher = new MessageDispatcher(output, authentication: new TestLogin(), simple: export);
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        output.Trace.Clear();
        await dispatcher.DispatchAsync(Query.Create("COPY t TO STDOUT"));
        export.Result = QueryResult.Complete(CommandComplete.Create("BEGIN"));
        await dispatcher.DispatchAsync(Query.Create("BEGIN"));
        Assert.That(output.Trace.Select(s => s[..2]), Is.EqualTo(new[] { "48", "64", "fl", "45", "5A", "fl", "43", "5A", "fl" }));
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

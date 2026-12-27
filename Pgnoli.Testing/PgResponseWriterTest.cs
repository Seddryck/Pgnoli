using F = Pgnoli.Messages.Frontend.Copy;
using Pgnoli.Messages.Backend.Copy;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Server;

namespace Pgnoli.Testing;

public sealed class PgResponseWriterTest
{
    private sealed class Sink : IMessageOutput
    {
        public readonly List<string> Frames = new();
        public Func<ValueTask>? OnRow;
        public ValueTask WriteAsync(Message message, CancellationToken token)
        {
            Frames.Add(Convert.ToHexString(message.GetBytes()));
            return message is DataRow or CopyData && OnRow != null ? OnRow() : default;
        }
        public ValueTask FlushAsync(CancellationToken token) => default;
        public string Tags => string.Concat(Frames.Select(hex => (char)Convert.ToByte(hex[..2], 16)));
    }

    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(AuthenticationResult.Accept());
    }

    private sealed class Simple : SimpleQueryHandler
    {
        public Func<PgResponseWriter, CancellationToken, ValueTask> Write = null!;
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
            => new(PgResponseWriter.Stream(Write));
    }

    private static async Task Run(Sink sink, Func<PgResponseWriter, CancellationToken, ValueTask> write,
        CancellationToken token = default)
    {
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), simple: new Simple { Write = write });
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        sink.Frames.Clear();
        await dispatcher.DispatchAsync(Query.Create("x"), token);
    }

    [Test]
    public async Task MultipleStatementsAndMixedFormats()
    {
        var sink = new Sink();
        await Run(sink, async (response, ct) =>
        {
            await response.WriteResultAsync(Array.Empty<int>(), s => s.Column("n", n => n), ct);
            await response.WriteScalarAsync("n", 42, ct);
            await using var rows = await response.ResultSet().With<int>("i", EncodingFormat.Binary)
                .With(new FieldDescription("s", 0, 0, new Pgnoli.Types.PgTypes.PgType(25, -1, -1), EncodingFormat.Text)).BeginAsync(ct);
            await rows.WriteRowAsync(ct, 1, null);
            await rows.WriteRowAsync(ct, 2, "");
            await rows.CompleteAsync(ct);
            Assert.Throws<InvalidOperationException>(() => rows.CompleteAsync(ct));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await rows.WriteRowAsync(ct, 3, ""));
            await response.CompleteAsync("CREATE TABLE", ct);
            await response.CompleteAsync("UPDATE", 12, ct);
        });
        Assert.That(sink.Tags, Is.EqualTo("TCTDCTDDCCCZ"));
        Assert.That(sink.Frames[1], Is.EqualTo("430000000D53454C454354203000"));
        Assert.That(sink.Frames[3], Is.EqualTo("440000000C0001000000023432"));
        Assert.That(sink.Frames[4], Is.EqualTo("430000000D53454C454354203100"));
        Assert.That(sink.Frames[6], Is.EqualTo("440000001200020000000400000001FFFFFFFF"));
        Assert.That(sink.Frames[7], Is.EqualTo("44000000120002000000040000000200000000"));
        Assert.That(sink.Frames[8], Is.EqualTo("430000000D53454C454354203200"));
        Assert.That(sink.Frames[9], Is.EqualTo("4300000011435245415445205441424C4500"));
        Assert.That(sink.Frames[10], Is.EqualTo("430000000E55504441544520313200"));
    }

    [Test]
    public async Task BackpressureStopsEnumeration()
    {
        int produced = 0;
        async IAsyncEnumerable<int> Source()
        {
            await Task.Yield();
            while (produced < 10000)
                yield return ++produced;
        }

        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new Sink { OnRow = () => { started.TrySetResult(true); return new ValueTask(gate.Task); } };
        var task = Run(sink, (response, ct) => response.WriteResultAsync(Source(), s => s.Column("n", n => n), ct));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(produced, Is.EqualTo(1));
        gate.SetResult(true);
        await task;
        Assert.That(sink.Frames, Has.Count.EqualTo(10003));
        Assert.That(sink.Frames[^2], Is.EqualTo("430000001153454C45435420313030303000"));
    }

    [Test]
    public async Task ProducerFailureCanEndWithOneApplicationError()
    {
        static IEnumerable<int> Source()
        {
            yield return 1;
            throw new FormatException();
        }

        var sink = new Sink();
        await Run(sink, async (response, ct) =>
        {
            try
            {
                await response.WriteResultAsync(Source(), s => s.Column("n", n => n), ct);
            }
            catch (FormatException)
            {
                await response.ErrorAsync("22000", "Invalid input", ct);
                Assert.Throws<InvalidOperationException>(() => response.ErrorAsync("22000", "Duplicate", ct));
            }
        });
        Assert.That(sink.Tags, Is.EqualTo("TDEZ"));
    }

    [TestCase("cancel", typeof(OperationCanceledException))]
    [TestCase("write", typeof(IOException))]
    [TestCase("dispose", typeof(InvalidOperationException))]
    [TestCase("type", typeof(InvalidCastException))]
    [TestCase("count", typeof(ArgumentException))]
    [TestCase("producer", typeof(FormatException))]
    public void PartialFailureNeverCompletes(string reason, Type exception)
    {
        using var cancellation = new CancellationTokenSource();
        var sink = new Sink();
        if (reason == "write")
            sink.OnRow = () => throw new IOException();
        Assert.ThrowsAsync(exception, () => Run(sink, async (response, ct) =>
        {
            await using var rows = await response.ResultSet().With<int>("n").BeginAsync(ct);
            await rows.WriteRowAsync(ct, 1);
            switch (reason)
            {
                case "cancel": cancellation.Cancel(); await rows.CompleteAsync(ct); break;
                case "producer": throw new FormatException();
                case "type": await rows.WriteRowAsync(ct, "1"); break;
                case "count": await rows.WriteRowAsync(ct); break;
            }
        }, cancellation.Token));
        Assert.That(sink.Tags, Is.EqualTo("TD"));
    }

    private sealed class Export : ExtendedQueryHandler
    {
        public bool Fail;
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
            => new(CopyOutStream.Export(new CopyFormat(EncodingFormat.Text), async (stream, ct) =>
            {
                await stream.WriteAsync(new byte[] { 1, 2, 3 }, ct);
                if (Fail)
                    throw new IOException();
                return 17;
            }, 2));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CopyWaitsForSync(bool fail)
    {
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), extended: new Export { Fail = fail });
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        sink.Frames.Clear();
        await dispatcher.DispatchAsync(Parse.Sql("COPY t TO STDOUT").Build());
        await dispatcher.DispatchAsync(Bind.UnnamedPortal.Build());
        await dispatcher.DispatchAsync(Execute.Create("", 0));
        Assert.That(sink.Tags, Is.EqualTo(fail ? "12HdE" : "12HddcC"));
        if (fail)
            await dispatcher.DispatchAsync(Execute.Create("", 0));
        await dispatcher.DispatchAsync(Sync.Create());
        Assert.That(sink.Tags, Is.EqualTo(fail ? "12HdEZ" : "12HddcCZ"));
    }

    private sealed class Import : ExtendedQueryHandler
    {
        public QueryResult Result = null!;
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
            => new(Result);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ImportChecksTerminatorAndWaitsForSync(bool fail)
    {
        var sink = new Sink();
        var frames = new Queue<Message>();
        frames.Enqueue(F.CopyData.Create(new byte[] { 42 }));
        frames.Enqueue(fail ? F.CopyFail.Create("stop") : F.CopyDone.Create());
        var result = CopyInStream.Import(new CopyFormat(EncodingFormat.Binary),
            ct => new(frames.Dequeue()), async (stream, ct) =>
            {
                var count = await stream.ReadAsync(new byte[1], ct);
                return (ulong)count;
            });
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), extended: new Import { Result = result });
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        sink.Frames.Clear();
        await dispatcher.DispatchAsync(Parse.Sql("COPY t FROM STDIN").Build());
        await dispatcher.DispatchAsync(Bind.UnnamedPortal.Build());
        await dispatcher.DispatchAsync(Execute.Create("", 0));
        Assert.That(frames, Is.Empty);
        Assert.That(sink.Tags, Is.EqualTo(fail ? "12GE" : "12GC"));
        await dispatcher.DispatchAsync(Sync.Create());
        Assert.That(sink.Tags, Is.EqualTo(fail ? "12GEZ" : "12GCZ"));
    }

    private static async Task RunImport(Sink sink, QueryResult result, CancellationToken token = default)
    {
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), simple: new SimpleCopy { Result = result });
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        sink.Frames.Clear();
        await dispatcher.DispatchAsync(Query.Create("COPY t FROM STDIN"), token);
        await dispatcher.DispatchAsync(F.CopyData.Create(new byte[] { 1 }));
        await dispatcher.DispatchAsync(F.CopyDone.Create());
    }

    [Test]
    public async Task CopyFailCannotBeSwallowedByConsumer()
    {
        var sink = new Sink();
        string? reason = null;
        var result = CopyInStream.Import(new CopyFormat(EncodingFormat.Text), ct => new(F.CopyFail.Create("arrêt")),
            async (stream, ct) =>
            {
                try { Assert.That(await stream.ReadAsync(new byte[2], ct), Is.Zero); }
                catch (CopyFailException ex) { reason = ex.Reason; }
                return 0;
            });
        await RunImport(sink, result);
        Assert.That(reason, Is.EqualTo("arrêt"));
        Assert.That(sink.Tags, Is.EqualTo("GEZ"));
        Assert.That(sink.Frames[1], Does.Contain("433537303134004D617272C3AA7400"));
    }

    [TestCase("empty", "GCZ")]
    [TestCase("dispose", "GEZ")]
    [TestCase("decoder", "GEZ")]
    [TestCase("trailing", "GEZ")]
    public async Task SimpleImport(string scenario, string tags)
    {
        var sink = new Sink();
        Message frame = scenario == "trailing" ? F.CopyData.Create(new byte[] { 1 }) : F.CopyDone.Create();
        var result = CopyInStream.Import(new CopyFormat(EncodingFormat.Text), ct => new(frame), async (stream, ct) =>
        {
            if (scenario == "dispose") stream.Dispose();
            if (scenario == "trailing") return 0;
            Assert.That(await stream.ReadAsync(new byte[2], ct), Is.Zero);
            if (scenario == "decoder") throw new InvalidDataException();
            return 0;
        });
        await RunImport(sink, result);
        Assert.That(sink.Tags, Is.EqualTo(tags));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void InterruptedImportCannotComplete(bool timeout)
    {
        var sink = new Sink();
        using var cancellation = new CancellationTokenSource();
        ValueTask<Message?> Next(CancellationToken token)
        {
            if (timeout) cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return default;
        }
        var result = CopyInStream.Import(new CopyFormat(EncodingFormat.Text), Next, async (stream, ct) =>
        {
            Assert.That(await stream.ReadAsync(new byte[2], ct), Is.Zero);
            return 0;
        });
        var error = timeout ? typeof(OperationCanceledException) : typeof(EndOfStreamException);
        Assert.ThrowsAsync(error, () => RunImport(sink, result, cancellation.Token));
        Assert.That(sink.Tags, Is.EqualTo("G"));
    }

    private sealed class SimpleCopy : SimpleQueryHandler
    {
        public QueryResult Result = null!;
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
            => new(Result);
    }

    private static async Task ExportAsync(Sink sink, Func<CopyOutStream, CancellationToken, ValueTask<ulong>> produce,
        CancellationToken token = default)
    {
        var handler = new SimpleCopy { Result = CopyOutStream.Export(new CopyFormat(EncodingFormat.Text), produce, 2) };
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), simple: handler);
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        sink.Frames.Clear();
        await dispatcher.DispatchAsync(Query.Create("COPY t TO STDOUT"), token);
    }

    [Test]
    public async Task CopyAwaitsSinkBeforeReadingMore()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new Sink { OnRow = () => new ValueTask(gate.Task) };
        var task = ExportAsync(sink, async (stream, token) =>
        {
            await stream.WriteAsync(new byte[] { 0, 1, 2, 3 }, token);
            return 7;
        });
        Assert.That(task.IsCompleted, Is.False);
        Assert.That(sink.Tags, Is.EqualTo("Hd"));
        gate.SetResult();
        await task;
        Assert.That(sink.Frames, Is.EqualTo(new[]
        {
            "4800000007000000", "64000000060001", "64000000060203", "6300000004",
            "430000000B434F5059203700", "5A0000000549"
        }));
    }

    [Test]
    public void CopyTransportFailureAndCancellationStopDispatch()
    {
        var sink = new Sink { OnRow = () => throw new IOException() };
        Assert.ThrowsAsync<IOException>(() => ExportAsync(sink, async (stream, token) =>
        {
            await stream.WriteAsync(new byte[2], token);
            return 1;
        }));
        Assert.That(sink.Tags, Is.EqualTo("Hd"));

        using var cancellation = new CancellationTokenSource();
        sink.OnRow = null;
        Assert.ThrowsAsync<OperationCanceledException>(() => ExportAsync(sink, async (stream, token) =>
        {
            await stream.WriteAsync(new byte[3], token);
            cancellation.Cancel();
            return 1;
        }, cancellation.Token));
        Assert.That(sink.Tags, Is.EqualTo("Hd"));
    }

    private sealed class Extended : ExtendedQueryHandler
    {
        private int calls;
        public override ValueTask<Preparation> PrepareAsync(SessionContext session, Parse parse, CancellationToken token)
            => new(new Preparation(new[] { FieldDescription.Int("n", EncodingFormat.Text) }));

        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Execute execute, CancellationToken token)
            => new(PgResponseWriter.Stream(async (response, ct) =>
            {
                await using var rows = await response.BeginPortalAsync(ct);
                await rows.WriteRowAsync(ct, ++calls);
                if (calls == 1) await rows.SuspendAsync(ct);
                else if (calls == 2) await rows.CompleteAsync(ct);
                else await response.ErrorAsync("42601", "x", ct);
            }));
    }

    [Test]
    public async Task PortalUsesDescribeAndRecoversOnceAtSync()
    {
        var sink = new Sink();
        using var dispatcher = new MessageDispatcher(sink, authentication: new Login(), extended: new Extended());
        await dispatcher.DispatchAsync(Startup.Message("u", "d").Build());
        sink.Frames.Clear();
        await dispatcher.DispatchAsync(Parse.Sql("x").Build());
        var bind = Bind.UnnamedPortal.WithResultFormat(EncodingFormat.Binary).Build();
        await dispatcher.DispatchAsync(bind);
        await dispatcher.DispatchAsync(Describe.UnnamedPortal.Build());
        var execute = Execute.Create("", 1);
        await dispatcher.DispatchAsync(execute);
        await dispatcher.DispatchAsync(execute);
        Assert.That(sink.Tags, Is.EqualTo("12TDsDC"));
        Assert.That(sink.Frames[3], Is.EqualTo("440000000E00010000000400000001"));
        Assert.That(sink.Frames[6], Is.EqualTo("430000000D53454C454354203200"));
        await dispatcher.DispatchAsync(bind);
        await dispatcher.DispatchAsync(execute);
        await dispatcher.DispatchAsync(execute);
        Assert.That(sink.Tags, Is.EqualTo("12TDsDC2DE"));
        await dispatcher.DispatchAsync(Sync.Create());
        Assert.That(sink.Tags, Is.EqualTo("12TDsDC2DEZ"));
    }
}

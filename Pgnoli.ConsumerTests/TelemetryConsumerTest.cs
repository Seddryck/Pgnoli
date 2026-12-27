using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Server;

namespace Pgnoli.ConsumerTests;

[NonParallelizable]
public class TelemetryConsumerTest
{
    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(AuthenticationResult.Accept());
    }

    private sealed class Results : SimpleQueryHandler
    {
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
            => new(PgResponseWriter.Stream(async (response, ct) =>
            {
                await using var result = await response.ResultSet().With<string>("private").BeginAsync(ct);
                for (int i = 0; i < 100; i++)
                    await result.WriteRowAsync(ct, "private");
                await result.CompleteAsync(ct);
                await response.WriteScalarAsync("private", 42, ct);
            }));
    }

    [Test]
    public async Task ConnectionAggregatesRowsPerResult()
    {
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Pgnoli",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = spans.Add
        };
        ActivitySource.AddActivityListener(listener);
        long rows = 0, bytes = 0, received = 0;
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, owner) =>
        {
            if (instrument.Meter.Name == "Pgnoli") owner.EnableMeasurementEvents(instrument);
        };
        meter.SetMeasurementEventCallback<long>((i, value, _, _) =>
        {
            if (i.Name == "pgnoli.rows.sent") rows += value;
            if (i.Name == "pgnoli.bytes.sent") bytes += value;
            if (i.Name == "pgnoli.messages.received") received += value;
        });
        meter.Start();
        var input = new Pipe();
        var output = new Pipe();
        await input.Writer.WriteAsync(Startup.Message("private", "db").Build().GetBytes());
        await input.Writer.WriteAsync(Query.Create("private").GetBytes());
        await input.Writer.CompleteAsync();
        var dispatcher = new MessageDispatcher(new BackendMessageWriter(output.Writer),
            authentication: new Login(), simple: new Results());
        await PgConnection.RunAsync(new FrontendMessageReader(input.Reader), dispatcher);
        await input.Reader.CompleteAsync();
        await output.Writer.CompleteAsync();
        var read = await output.Reader.ReadAsync();
        Assert.That(bytes, Is.EqualTo(read.Buffer.Length));
        output.Reader.AdvanceTo(read.Buffer.End);
        await output.Reader.CompleteAsync();
        Assert.That(received, Is.EqualTo(2));
        Assert.That(rows, Is.EqualTo(101));
        var results = spans.Where(s => s.OperationName == "pgnoli.result").ToList();
        Assert.That(results.Select(s => s.GetTagItem("rows")), Is.EqualTo(new[] { 100L, 1L }));
        Assert.That(results.All(s => s.Parent?.OperationName == "pgnoli.response"), Is.True);
        Assert.That(string.Join(" ", spans.SelectMany(s => s.TagObjects)), Does.Not.Contain("private"));
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> data, Segment? previous = null)
        {
            Memory = data;
            if (previous == null) return;
            RunningIndex = previous.Memory.Length;
            previous.Next = this;
        }
    }

    [Test, Explicit("Synchronous codec microbenchmark")]
    public void MeasureCodecOverhead()
    {
        var frame = Convert.FromHexString("510000000D53454C454354203100");
        var first = new Segment(frame.AsMemory(0, 6));
        var last = new Segment(frame.AsMemory(6), first);
        var split = new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
        var parser = new FrontendParser();
        using var session = new SessionContext(Startup.Message("u", "d").Build());
        var rows = session.UseRows(new[] { FieldDescription.Int("n", EncodingFormat.Binary) });

        void Run(string mode)
        {
            Measure(mode, "query", 100000, () => Query.Create("SELECT 1"));
            Measure(mode, "fragmented", 100000, () =>
            {
                parser.TryParse(split.Slice(0, 6), out _, out _);
                parser.TryParse(split, out _, out _);
            });
            Measure(mode, "1000 rows", 100, () =>
            {
                for (int i = 0; i < 1000; i++) rows.Build(i);
            });
        }

        Run("off");
        using var meter = new MeterListener();
        meter.InstrumentPublished = (instrument, owner) =>
        {
            if (instrument.Meter.Name == "Pgnoli") owner.EnableMeasurementEvents(instrument);
        };
        meter.SetMeasurementEventCallback<long>((_, _, _, _) => { });
        meter.SetMeasurementEventCallback<double>((_, _, _, _) => { });
        meter.Start();
        Run("on");
    }

    private static void Measure(string mode, string name, int count, Action operation)
    {
        var rates = new double[5];
        for (int i = 0; i < count / 2; i++) operation();
        long bytes = 0;
        for (int sample = 0; sample < rates.Length; sample++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++) operation();
            var elapsed = Stopwatch.GetTimestamp() - start;
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            rates[sample] = count * (double)Stopwatch.Frequency / elapsed;
        }
        Array.Sort(rates);
        TestContext.WriteLine($"{mode} {name}: {rates[2]:F0} ops/s, {bytes / (5.0 * count):F1} B/op");
    }
}

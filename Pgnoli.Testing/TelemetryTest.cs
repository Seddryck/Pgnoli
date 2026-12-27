using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Server;
using B = Pgnoli.Messages.Backend.Copy;

namespace Pgnoli.Testing;

[NonParallelizable]
public class TelemetryTest
{
    // Explicitly detach subscriptions before disposal on older runtimes.
    private sealed class Subscription : IDisposable
    {
        private readonly List<Instrument> instruments = new();
        public MeterListener Meter { get; } = new();

        public Subscription()
        {
            Meter.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name != "Pgnoli") return;
                instruments.Add(instrument);
                listener.EnableMeasurementEvents(instrument);
            };
        }

        public void Dispose()
        {
            foreach (var instrument in instruments) Meter.DisableMeasurementEvents(instrument);
            Meter.Dispose();
        }
    }

    private sealed class Capture : IDisposable
    {
        private readonly Subscription subscription = new();
        private readonly ActivityListener listener = new();
        public readonly List<Activity> Spans = new();
        public readonly List<string> Tags = new();
        public readonly List<string> CopyDirections = new();
        private readonly List<(string Name, double Value)> samples = new();

        public Capture()
        {
            var meter = subscription.Meter;
            meter.SetMeasurementEventCallback<long>((i, v, tags, _) => Record(i, v, tags));
            meter.SetMeasurementEventCallback<double>((i, v, tags, _) => Record(i, v, tags));
            meter.Start();
            listener.ShouldListenTo = source => source.Name == "Pgnoli";
            listener.Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData;
            listener.ActivityStopped = activity =>
            {
                Spans.Add(activity);
                Tags.AddRange(activity.TagObjects.Select(t => t.ToString()));
            };
            ActivitySource.AddActivityListener(listener);
        }

        private void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            samples.Add((instrument.Name, value));
            foreach (var tag in tags)
            {
                Tags.Add(tag.ToString());
                if (instrument.Name == "pgnoli.copy.bytes" && tag.Key == "direction")
                    CopyDirections.Add((string)tag.Value!);
            }
        }

        public double[] Values(string name) => samples.Where(s => s.Name == "pgnoli." + name).Select(s => s.Value).ToArray();
        public Activity Span(string name) => Spans.Single(s => s.OperationName == "pgnoli." + name);
        public void Dispose()
        {
            listener.Dispose();
            subscription.Dispose();
        }
    }

    [Test]
    public void PartialAndCachedReadsDoNotRepeatMeasurements()
    {
        using var capture = new Capture();
        var parser = new FrontendParser();
        var input = Convert.FromHexString("510000000D53454C4543542031005300000004");
        for (int i = 0; i < 14; i++)
            Assert.That(parser.TryParse(input.AsSpan(0, i), out _, out _), Is.False);
        var query = parser.Parse(input, 0, out _);
        query.Read();
        MessageSerializer.Serialize(query);
        query.GetBytes();
        Assert.Catch(() => parser.Parse(Convert.FromHexString("FF00000004"), 0, out _));
        Assert.Catch(() => parser.Parse(Convert.FromHexString("510000000578"), 0, out _));
        Assert.That(capture.Values("protocol.errors"), Is.EqualTo(new[] { 1, 1 }));
        Assert.That(capture.Values("messages.received"), Is.EqualTo(new[] { 1 }));
        Assert.That(capture.Values("bytes.received"), Is.EqualTo(new[] { 14 }));
        Assert.That(capture.Values("message.size"), Is.EqualTo(new[] { 14, 14 }));
        Assert.That(capture.Values("serialization.duration"), Has.Length.EqualTo(1));
        Assert.That(capture.Values("deserialization.duration"), Has.Length.EqualTo(1));
        Assert.That(capture.Values("messages.sent"), Is.Empty);
    }

    private sealed class PrivateFrame : CodeMessage
    {
        public PrivateFrame() : base('d') { }
        protected internal override void WritePayload(Pgnoli.Buffer buffer) => buffer.WriteInt(42);
        protected internal override void ReadPayload(Pgnoli.Buffer buffer) => buffer.ReadInt();
    }

    [Test]
    public async Task OnlySuccessfulBatchesCountIncludingCopySubset()
    {
        using var capture = new Capture();
        var pipe = new Pipe();
        var writer = new BackendMessageWriter(pipe.Writer);
        await writer.WriteAsync(new PrivateFrame());
        await writer.WriteAsync(B.CopyData.Create(new byte[4]));
        Assert.That(capture.Values("messages.sent"), Is.Empty);
        await writer.FlushAsync();
        await writer.FlushAsync();
        await pipe.Reader.CompleteAsync();
        await writer.WriteAsync(B.CopyData.Create(new byte[4]));
        Assert.ThrowsAsync<IOException>(() => writer.FlushAsync().AsTask());
        await pipe.Writer.CompleteAsync();
        Assert.That(capture.Values("messages.sent").Sum(), Is.EqualTo(2));
        Assert.That(capture.Values("bytes.sent").Sum(), Is.EqualTo(18));
        Assert.That(capture.Values("copy.bytes").Sum(), Is.EqualTo(4));
        Assert.That(capture.Tags, Does.Contain("[message.kind, other]"));
        Assert.That(string.Join(" ", capture.Tags), Does.Not.Contain("PrivateFrame"));
        Assert.That(capture.Spans.Last().Status, Is.EqualTo(ActivityStatusCode.Error));
    }

    private sealed class Transfers : SimpleQueryHandler
    {
        private readonly FrontendMessageReader reader;
        public Transfers(FrontendMessageReader reader) => this.reader = reader;

        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        {
            var format = new CopyFormat(EncodingFormat.Binary, EncodingFormat.Binary);
            if (query.Payload.Sql == "import")
                return new(CopyInStream.Import(format, reader.ReadAsync, async (stream, ct) =>
                {
                    var buffer = new byte[1];
                    while (await stream.ReadAsync(buffer, ct) != 0) { }
                    return 1;
                }));
            return new(CopyOutStream.Export(format, async (stream, ct) =>
            {
                await stream.WriteAsync(new byte[5], ct);
                return 1;
            }, payloadSize: 2));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ConnectionMeasuresCopyPayloadOnceAcrossChunksAndRecovery(bool abort)
    {
        using var capture = new Capture();
        var input = new Pipe();
        var output = new Pipe();
        var reader = new FrontendMessageReader(input.Reader);
        var dispatcher = new MessageDispatcher(new BackendMessageWriter(output.Writer),
            authentication: new Login(), simple: new Transfers(reader));
        await input.Writer.WriteAsync(Startup.Message("user", "db").Build().GetBytes());
        await input.Writer.WriteAsync(Query.Create("import").GetBytes());
        // Empty frame, two bytes, one byte, then CopyFail("secret") or CopyDone.
        await input.Writer.WriteAsync(Convert.FromHexString("6400000004640000000600FF640000000501"));
        await input.Writer.WriteAsync(Convert.FromHexString(abort ? "660000000B73656372657400" : "6300000004"));
        await input.Writer.WriteAsync(Query.Create("export").GetBytes());
        await input.Writer.CompleteAsync();
        await PgConnection.RunAsync(reader, dispatcher);
        await input.Reader.CompleteAsync();
        await output.Writer.CompleteAsync();
        var frames = await output.Reader.ReadAsync();
        Assert.That(capture.Values("bytes.sent").Sum(), Is.EqualTo(frames.Buffer.Length));
        output.Reader.AdvanceTo(frames.Buffer.End);
        await output.Reader.CompleteAsync();

        Assert.That(capture.Values("copy.bytes"), Is.EqualTo(new[] { 0, 2, 1, 5 }));
        Assert.That(capture.CopyDirections, Is.EqualTo(new[] { "received", "received", "received", "sent" }));
        Assert.That(capture.Values("rows.sent"), Is.Empty);
        Assert.That(capture.Values("protocol.errors").Sum(), Is.EqualTo(abort ? 1 : 0));
        Assert.That(capture.Span("copy.in").Status, Is.EqualTo(abort ? ActivityStatusCode.Error : ActivityStatusCode.Unset));
        Assert.That(capture.Span("copy.out").Parent?.OperationName, Is.EqualTo("pgnoli.dispatch"));
        Assert.That(capture.Span("copy.out").Status, Is.EqualTo(ActivityStatusCode.Unset));
        Assert.That(string.Join(" ", capture.Tags), Does.Not.Contain("secret"));
    }

    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(AuthenticationResult.Accept());
    }

    private sealed class Challenge : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => request is Startup
                ? new(AuthenticationResult.Challenge(Pgnoli.Messages.Backend.Authentication.CleartextPassword.Create()))
                : throw new IOException("secret exception");
    }

    [Test]
    public async Task FailedAuthenticationKeepsCredentialsAndExceptionPrivate()
    {
        using var capture = new Capture();
        using var dispatcher = new MessageDispatcher(new Sink(), authentication: new Challenge());
        await dispatcher.DispatchAsync(Startup.Message("secret", "db").Build());
        var password = Pgnoli.Messages.Frontend.Authentication.Password.Create("secret password");
        Assert.ThrowsAsync<IOException>(() => dispatcher.DispatchAsync(password).AsTask());
        var span = capture.Span("authentication");
        Assert.That(span.Status, Is.EqualTo(ActivityStatusCode.Error));
        Assert.That(span.StatusDescription, Is.Null);
        Assert.That(span.Events, Is.Empty);
        Assert.That(string.Join(" ", capture.Tags), Does.Not.Contain("secret"));
    }

    private sealed class Sink : IMessageOutput
    {
        public ValueTask WriteAsync(Message message, CancellationToken token) => default;
        public ValueTask FlushAsync(CancellationToken token) => default;
    }

    private sealed class Queries : SimpleQueryHandler
    {
        public Activity? Execution;
        public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
        {
            using var execution = new Activity("host.execute").Start();
            Execution = execution;
            return new(QueryResult.Complete(CommandComplete.Create("SELECT", 0)));
        }
    }

    [Test]
    public async Task CoreDispatchAndSyncRecovery()
    {
        using var capture = new Capture();
        var queries = new Queries();
        using var dispatcher = new MessageDispatcher(new Sink(), authentication: new Login(), simple: queries);
        await dispatcher.DispatchAsync(Startup.Message("secret", "db").Build());
        await dispatcher.DispatchAsync(Query.Create("secret"));
        await dispatcher.DispatchAsync(Execute.Create("secret", 1));
        await dispatcher.DispatchAsync(Sync.Create());
        Assert.That(capture.Span("authenticate").Parent, Is.SameAs(capture.Span("startup")));
        Assert.That(queries.Execution!.Parent!.Parent, Is.SameAs(capture.Span("query")));
        Assert.That(capture.Span("extended").Status, Is.EqualTo(ActivityStatusCode.Error));
        Assert.That(capture.Span("recovery").Status, Is.Not.EqualTo(ActivityStatusCode.Error));
        Assert.That(capture.Values("protocol.errors"), Is.EqualTo(new[] { 1 }));
        Assert.That(string.Join(" ", capture.Tags), Does.Not.Contain("secret"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DisconnectBalancesSession(bool cancel)
    {
        using var capture = new Capture();
        var pipe = new Pipe();
        using var source = new CancellationTokenSource();
        var dispatcher = new MessageDispatcher(new Sink(), authentication: new Login());
        await pipe.Writer.WriteAsync(Startup.Message("user", "db").Build().GetBytes());
        var run = PgConnection.RunAsync(new FrontendMessageReader(pipe.Reader), dispatcher, source.Token);
        Assert.That(capture.Values("sessions.active"), Is.EqualTo(new[] { 1 }));
        if (cancel)
        {
            source.Cancel();
            Assert.CatchAsync<OperationCanceledException>(() => run);
            Assert.That(capture.Span("connection").GetTagItem("outcome"), Is.EqualTo("cancelled"));
        }
        await pipe.Writer.CompleteAsync();
        if (!cancel) await run;
        await pipe.Reader.CompleteAsync();
        Assert.That(dispatcher.Session, Is.Null);
        Assert.That(capture.Values("sessions.active"), Is.EqualTo(new[] { 1, -1 }));
        Assert.That(capture.Values("connection.duration"), Has.Length.EqualTo(1));
        Assert.That(capture.Span("startup").Parent, Is.SameAs(capture.Span("connection")));
    }

    [Test]
    public async Task ListenerFailuresPreserveBytesAndAmbientActivity()
    {
        using var subscription = new Subscription();
        var meter = subscription.Meter;
        meter.SetMeasurementEventCallback<long>((_, _, _, _) => throw new Exception());
        meter.Start();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Pgnoli",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = _ => throw new Exception()
        };
        ActivitySource.AddActivityListener(listener);
        var parent = Activity.Current;
        var pipe = new Pipe();
        await new BackendMessageWriter(pipe.Writer, 1).WriteAsync(Sync.Create());
        Assert.That(Activity.Current, Is.SameAs(parent));
        var result = await pipe.Reader.ReadAsync();
        Assert.That(Convert.ToHexString(result.Buffer.FirstSpan), Is.EqualTo("5300000004"));
        pipe.Reader.AdvanceTo(result.Buffer.End);
        await pipe.Reader.CompleteAsync();
        await pipe.Writer.CompleteAsync();
    }
}

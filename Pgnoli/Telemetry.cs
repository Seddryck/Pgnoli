using System.Diagnostics;
using System.Diagnostics.Metrics;
using Pgnoli.Messages;

namespace Pgnoli;

internal static class Telemetry
{
    private static readonly Meter Meter = new("Pgnoli");
    private static readonly ActivitySource? Source = Publish(() => new ActivitySource("Pgnoli"));
    private static readonly Counter<long>? Received = Publish(() => Meter.CreateCounter<long>("pgnoli.messages.received", "{message}"));
    private static readonly Counter<long>? BytesReceived = Publish(() => Meter.CreateCounter<long>("pgnoli.bytes.received", "By"));
    private static readonly Counter<long>? Sent = Publish(() => Meter.CreateCounter<long>("pgnoli.messages.sent", "{message}"));
    private static readonly Counter<long>? BytesSent = Publish(() => Meter.CreateCounter<long>("pgnoli.bytes.sent", "By"));
    private static readonly Counter<long>? Rows = Publish(() => Meter.CreateCounter<long>("pgnoli.rows.sent", "{row}"));
    private static readonly Counter<long>? Copy = Publish(() => Meter.CreateCounter<long>("pgnoli.copy.bytes", "By"));
    private static readonly Counter<long>? Errors = Publish(() => Meter.CreateCounter<long>("pgnoli.protocol.errors", "{error}"));
    private static readonly Histogram<long>? Size = Publish(() => Meter.CreateHistogram<long>("pgnoli.message.size", "By"));
    internal static readonly Histogram<double>? Encode = Publish(() => Meter.CreateHistogram<double>("pgnoli.serialization.duration", "s"));
    internal static readonly Histogram<double>? Decode = Publish(() => Meter.CreateHistogram<double>("pgnoli.deserialization.duration", "s"));
    internal static readonly Histogram<double>? Lifetime = Publish(() => Meter.CreateHistogram<double>("pgnoli.connection.duration", "s"));
    internal static readonly UpDownCounter<long>? Active = Publish(() => Meter.CreateUpDownCounter<long>("pgnoli.sessions.active", "{session}"));

    // InstrumentPublished and ShouldListenTo also execute host code during initialization.
    private static T? Publish<T>(Func<T> create) where T : class
    {
        try { return create(); }
        catch (Exception) { return null; }
    }

    internal static bool Tracing => Source?.HasListeners() == true;
    internal static bool TrackWrites => Sent?.Enabled == true || BytesSent?.Enabled == true || Rows?.Enabled == true || Copy?.Enabled == true;

    internal static string Kind(Message message)
    {
        var type = message.GetType();
        return type.Assembly == typeof(Message).Assembly ? type.Name : "other";
    }

    internal static long Start(Histogram<double>? timer) => timer?.Enabled == true ? Stopwatch.GetTimestamp() : 0;
    internal static double Seconds(long start) => (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;

    // Listener callbacks run synchronously. Keep their failures out of the protocol.
    internal static void Frame(Message message, int bytes, long start, bool encoding)
    {
        if (start == 0 && Size?.Enabled != true && (encoding || !(Received?.Enabled == true || BytesReceived?.Enabled == true || Copy?.Enabled == true)))
            return;
        try
        {
            TagList tags = new() { { "message.kind", Kind(message) }, { "direction", encoding ? "encoded" : "received" } };
            if (start != 0)
                (encoding ? Encode : Decode)?.Record(Seconds(start), tags);
            Size?.Record(bytes, tags);
            if (!encoding)
            {
                Received?.Add(1, tags);
                BytesReceived?.Add(bytes, tags);
                if (message is Messages.Frontend.Copy.CopyData input)
                    Copy?.Add(input.Data.Length, tags);
                else if (message is Messages.Backend.Copy.CopyData output)
                    Copy?.Add(output.Data.Length, tags);
            }
        }
        catch (Exception) { }
    }

    internal static void Written(string kind, long count, long bytes, long rows, long copy)
    {
        try
        {
            TagList tags = new() { { "message.kind", kind }, { "direction", "sent" } };
            Sent?.Add(count, tags);
            BytesSent?.Add(bytes, tags);
            if (rows > 0) Rows?.Add(rows, tags);
            if (copy > 0) Copy?.Add(copy, tags);
        }
        catch (Exception) { }
    }

    internal static void Error(string stage)
    {
        try { Errors?.Add(1, new KeyValuePair<string, object?>("stage", stage)); }
        catch (Exception) { }
    }

    internal static TraceScope Trace(string name, Message? message = null)
    {
        if (Source?.HasListeners() != true) return default;
        var parent = Activity.Current;
        try
        {
            var activity = Source.StartActivity(name);
            if (activity != null && message != null)
                activity.SetTag("message.kind", Kind(message));
            return new TraceScope(activity, parent);
        }
        catch (Exception)
        {
            Activity.Current = parent;
            return default;
        }
    }

    internal readonly struct TraceScope : IDisposable
    {
        internal readonly Activity? Activity;
        private readonly Activity? parent;
        internal TraceScope(Activity? activity, Activity? parent) => (Activity, this.parent) = (activity, parent);

        internal void Fail(Exception? error = null)
        {
            Activity?.SetTag("outcome", error is OperationCanceledException ? "cancelled" : "error");
            Activity?.SetStatus(ActivityStatusCode.Error);
        }

        public void Dispose()
        {
            try { Activity?.Dispose(); }
            catch (Exception) { System.Diagnostics.Activity.Current = parent; }
        }
    }
}

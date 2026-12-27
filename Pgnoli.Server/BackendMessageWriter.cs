using System.Buffers;
using System.IO.Pipelines;
using Pgnoli.Handlers;
using Pgnoli.Messages;

namespace Pgnoli.Server;

/// <summary>Batches complete backend frames on a caller-owned pipe. Use one sequential producer.</summary>
public sealed class BackendMessageWriter : IMessageOutput
{
    private readonly PipeWriter output;
    private readonly int flushThreshold;
    private long pending;
    private Dictionary<string, Batch>? batches;
    private struct Batch { public long Count, Bytes, Rows, Copy; }

    public BackendMessageWriter(PipeWriter output, int flushThreshold = 64 * 1024)
    {
        this.output = output ?? throw new ArgumentNullException(nameof(output));
        if (flushThreshold < 1)
            throw new ArgumentOutOfRangeException(nameof(flushThreshold));
        this.flushThreshold = flushThreshold;
    }

    public ValueTask WriteAsync(Message message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        var frame = message.GetBytes();
        output.Write(frame);
        pending += frame.Length;
        if (Telemetry.TrackWrites)
        {
            batches ??= new();
            var kind = Telemetry.Kind(message);
            batches.TryGetValue(kind, out var batch);
            batch.Count++;
            batch.Bytes += frame.Length;
            if (message is Messages.Backend.Query.DataRow) batch.Rows++;
            if (message is Messages.Backend.Copy.CopyData data) batch.Copy += data.Data.Length;
            batches[kind] = batch;
        }
        return pending >= flushThreshold ? FlushAsync(cancellationToken) : default;
    }

    /// <summary>Await backpressure. On cancellation or failure, close the connection without retrying.</summary>
    public async ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        using var flush = Telemetry.Trace("pgnoli.flush");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsCanceled)
                throw new OperationCanceledException(cancellationToken);
            if (result.IsCompleted)
                throw new IOException("The peer stopped reading backend messages.");
            pending = 0;
            if (batches != null)
                foreach (var (kind, batch) in batches)
                    Telemetry.Written(kind, batch.Count, batch.Bytes, batch.Rows, batch.Copy);
        }
        catch (Exception error)
        {
            flush.Fail(error);
            throw;
        }
        finally { batches?.Clear(); }
    }
}

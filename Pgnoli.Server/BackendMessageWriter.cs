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
        return pending >= flushThreshold ? FlushAsync(cancellationToken) : default;
    }

    /// <summary>Await backpressure. On cancellation or failure, close the connection without retrying.</summary>
    public async ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        if (result.IsCanceled)
            throw new OperationCanceledException(cancellationToken);
        if (result.IsCompleted)
            throw new IOException("The peer stopped reading backend messages.");
        pending = 0;
    }
}

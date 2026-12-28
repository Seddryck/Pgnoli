using System.IO.Pipelines;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;

namespace Pgnoli.Server;

/// <summary>Reads owned frontend snapshots from a caller-owned pipe, one operation at a time.</summary>
public sealed class FrontendMessageReader
{
    private readonly FrontendParser parser;

    public FrontendDecodeContext Context
    {
        get => parser.Context;
        set => parser.Context = value;
    }
    private readonly PipeReader input;
    private readonly int maxFrameBytes;
    private long examinedBytes;

    /// <summary>Set between reads to interpret tag p according to this connection's outstanding challenge.</summary>
    public AuthenticationResponse ExpectedResponse
    {
        get => parser.ExpectedResponse;
        set => parser.ExpectedResponse = value;
    }

    public FrontendMessageReader(PipeReader input, int maxFrameBytes = 16 * 1024 * 1024)
        : this(input, PgMessageRegistry.Default, maxFrameBytes) { }

    public FrontendMessageReader(PipeReader input, PgMessageRegistry registry, int maxFrameBytes = 16 * 1024 * 1024)
    {
        parser = new FrontendParser(registry);
        this.input = input ?? throw new ArgumentNullException(nameof(input));
        if (maxFrameBytes < sizeof(int))
            throw new ArgumentOutOfRangeException(nameof(maxFrameBytes));
        this.maxFrameBytes = maxFrameBytes;
    }

    /// <summary>Returns null at clean EOF. Close the connection on malformed or truncated input.</summary>
    public ValueTask<Message?> ReadAsync(CancellationToken cancellationToken = default)
        => Telemetry.Tracing ? ReadTracedAsync(cancellationToken) : ReadCoreAsync(cancellationToken);

    private async ValueTask<Message?> ReadTracedAsync(CancellationToken cancellationToken)
    {
        using var read = Telemetry.Trace("pgnoli.read");
        try { return await ReadCoreAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception error)
        {
            read.Fail(error);
            throw;
        }
    }

    private async ValueTask<Message?> ReadCoreAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await input.ReadAsync(cancellationToken).ConfigureAwait(false);
            var buffer = result.Buffer;
            var consumed = buffer.Start;
            var examined = buffer.End;
            try
            {
                if (result.IsCanceled)
                {
                    // Preserve the previous examined position so new bytes are available on retry.
                    examined = buffer.GetPosition(examinedBytes);
                    throw new OperationCanceledException(cancellationToken);
                }

                if (parser.TryParse(buffer, out var message, out int count, maxFrameBytes))
                {
                    consumed = examined = buffer.GetPosition(count);
                    examinedBytes = 0;
                    return message;
                }

                examinedBytes = buffer.Length;
                if (result.IsCompleted)
                {
                    if (buffer.IsEmpty)
                        return null;
                    Telemetry.Error("truncated");
                    throw new EndOfStreamException($"Incomplete frontend frame ({buffer.Length} bytes).");
                }
            }
            finally
            {
                input.AdvanceTo(consumed, examined);
            }
        }
    }
}

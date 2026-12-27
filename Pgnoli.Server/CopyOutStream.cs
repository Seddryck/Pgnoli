using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Copy;
using Pgnoli.Messages.Backend.Query;

namespace Pgnoli.Server;

/// <summary>Sequential, write-only COPY payload stream. The dispatcher owns the connection.</summary>
public sealed class CopyOutStream : Stream
{
    private readonly IMessageOutput output;
    private readonly CancellationToken cancellation;
    private readonly byte[] chunk;
    private int used;
    private bool closed;
    private bool writing;
    private bool transportFailed;

    private enum Operation { Write, Drain, Flush }

    public CopyFormat Format { get; }
    public int PayloadSize => chunk.Length;

    private CopyOutStream(IMessageOutput output, CopyFormat format, int size, CancellationToken token)
        => (this.output, Format, chunk, cancellation) = (output, format, new byte[size], token);

    /// <summary>Return this result from Query or Execute. Return the logical row count from the producer
    /// to complete COPY. Throw or dispose early to abort. Await each operation before starting another.</summary>
    public static QueryResult Export(CopyFormat format,
        Func<CopyOutStream, CancellationToken, ValueTask<ulong>> produce, int payloadSize = 64 * 1024)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(produce);
        if (payloadSize < 1 || payloadSize > Array.MaxLength - 5)
            throw new ArgumentOutOfRangeException(nameof(payloadSize));

        return QueryResult.CopyOut(async (output, token) =>
        {
            using var stream = new CopyOutStream(output, format, payloadSize, token);
            await output.WriteAsync(CopyOutResponse.Create(format), token);
            ulong rows;
            try
            {
                rows = await produce(stream, token);
                await stream.TransferAsync(default, Operation.Drain, token);
            }
            catch (Exception ex) when (!stream.transportFailed && !stream.writing && !token.IsCancellationRequested)
            {
                // A producer error is recoverable. A failed transport must never be reused.
                var error = ex is OperationCanceledException
                    ? ErrorResponse.Error("57014", "COPY cancelled")
                    : ErrorResponse.Error("XX000", "COPY export failed");
                return QueryResult.Fail(error.Build());
            }
            token.ThrowIfCancellationRequested();
            await output.WriteAsync(CopyDone.Create(), token);
            return QueryResult.Complete(CommandComplete.Create("COPY", rows));
        });
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => !closed && !transportFailed;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        closed = true;
        base.Dispose(disposing);
    }

    public override void Write(byte[] buffer, int offset, int count)
        => WriteAsync(buffer, offset, count, cancellation).GetAwaiter().GetResult();

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => TransferAsync(buffer, Operation.Write, cancellationToken);

    public override void Flush() => FlushAsync(cancellation).GetAwaiter().GetResult();

    public override Task FlushAsync(CancellationToken cancellationToken)
        => TransferAsync(default, Operation.Flush, cancellationToken).AsTask();

    private async ValueTask TransferAsync(ReadOnlyMemory<byte> input, Operation operation, CancellationToken token)
    {
        if (closed)
            throw new ObjectDisposedException(nameof(CopyOutStream));
        if (writing || transportFailed)
            throw new InvalidOperationException("The COPY output is busy or has failed.");

        using var linked = token.CanBeCanceled && cancellation.CanBeCanceled && token != cancellation
            ? CancellationTokenSource.CreateLinkedTokenSource(token, cancellation) : null;
        token = linked?.Token ?? (token.CanBeCanceled ? token : cancellation);
        writing = true;
        try
        {
            token.ThrowIfCancellationRequested();
            await WriteChunksAsync(input, token).ConfigureAwait(false);
            if (operation != Operation.Write && used > 0)
            {
                await SendAsync(chunk.AsMemory(0, used), token).ConfigureAwait(false);
                used = 0;
            }
            if (operation == Operation.Flush)
                await SendAsync(default, token).ConfigureAwait(false);
        }
        catch
        {
            closed = true;
            throw;
        }
        finally { writing = false; }
    }

    private async ValueTask WriteChunksAsync(ReadOnlyMemory<byte> input, CancellationToken token)
    {
        while (!input.IsEmpty)
        {
            if (used == 0 && input.Length >= chunk.Length)
            {
                // CopyData takes its own snapshot. Skip the staging buffer for whole chunks.
                await SendAsync(input[..chunk.Length], token).ConfigureAwait(false);
                input = input[chunk.Length..];
                continue;
            }

            var count = Math.Min(input.Length, chunk.Length - used);
            input[..count].CopyTo(chunk.AsMemory(used));
            input = input[count..];
            used += count;
            if (used == chunk.Length)
            {
                await SendAsync(chunk, token).ConfigureAwait(false);
                used = 0;
            }
        }
    }

    private async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken token)
    {
        try
        {
            if (data.IsEmpty)
                await output.FlushAsync(token).ConfigureAwait(false);
            else
                await output.WriteAsync(CopyData.Create(data), token).ConfigureAwait(false);
        }
        catch
        {
            transportFailed = true;
            throw;
        }
        token.ThrowIfCancellationRequested();
    }
}

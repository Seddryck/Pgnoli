using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Copy;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Query;
using F = Pgnoli.Messages.Frontend.Copy;

namespace Pgnoli.Server;

/// <summary>A client cancelled an upload with CopyFail.</summary>
public sealed class CopyFailException : IOException
{
    public string Reason { get; }
    internal CopyFailException(string reason) : base(reason) => Reason = reason;
}

/// <summary>Sequential, read-only COPY payload stream. The host retains its connection reader.</summary>
public sealed class CopyInStream : Stream
{
    private readonly Func<CancellationToken, ValueTask<Message?>> readFrame;
    private readonly CancellationToken cancellation;
    private ReadOnlyMemory<byte> remaining;
    private bool closed;
    private bool reading;
    private bool done;
    private Exception? transportFailure;
    private CopyFailException? failure;

    public CopyFormat Format { get; }

    private CopyInStream(CopyFormat format, Func<CancellationToken, ValueTask<Message?>> read, CancellationToken token)
        => (Format, readFrame, cancellation) = (format, read, token);

    /// <summary>Return this result from Query or Execute. Pass the connection's existing ReadAsync
    /// and return the logical row count from the consumer. Only CopyDone permits success.</summary>
    public static QueryResult Import(CopyFormat format, Func<CancellationToken, ValueTask<Message?>> read,
        Func<CopyInStream, CancellationToken, ValueTask<ulong>> consume)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(consume);
        return QueryResult.CopyIn(async (output, token) =>
        {
            using var stream = new CopyInStream(format, read, token);
            await output.WriteAsync(CopyInResponse.Create(format), token);
            await output.FlushAsync(token);
            return await stream.ConsumeAsync(consume);
        });
    }

    private async ValueTask<QueryResult> ConsumeAsync(Func<CopyInStream, CancellationToken, ValueTask<ulong>> consume)
    {
        try
        {
            var rows = await consume(this, cancellation);
            // A decoder can reach its own end marker before the protocol terminator.
            if (!done && await ReadAsync(new byte[1], cancellation) != 0)
                throw new InvalidDataException("Unprocessed COPY data.");
            CheckReadable();
            return QueryResult.Complete(CommandComplete.Create("COPY", rows));
        }
        catch (Exception ex) when (transportFailure == null && !reading && !cancellation.IsCancellationRequested)
        {
            if (failure != null)
                return QueryResult.Fail(ErrorResponse.Error("57014", failure.Reason).Build());
            var error = ex is OperationCanceledException
                ? ErrorResponse.Error("57014", "COPY cancelled")
                : ErrorResponse.Error("XX000", "COPY import failed");
            return QueryResult.Fail(error.Build());
        }
    }

    public override bool CanRead => !closed && failure == null && transportFailure == null;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() { }
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        closed = true;
        remaining = default;
        base.Dispose(disposing);
    }

    public override int Read(byte[] buffer, int offset, int count)
        => ReadAsync(buffer, offset, count, cancellation).GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBufferArguments(buffer, offset, count);
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private void CheckReadable()
    {
        if (transportFailure != null)
            throw new IOException("The COPY input failed.", transportFailure);
        if (failure != null)
            throw failure;
        if (closed)
            throw new ObjectDisposedException(nameof(CopyInStream));
        if (reading)
            throw new InvalidOperationException("Await the current COPY read first.");
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        CheckReadable();
        using var linked = cancellation.CanBeCanceled && cancellationToken.CanBeCanceled && cancellation != cancellationToken
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellation, cancellationToken) : null;
        var token = linked?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : cancellation);
        token.ThrowIfCancellationRequested();
        if (buffer.IsEmpty || done)
            return 0;

        reading = true;
        try
        {
            while (remaining.IsEmpty && !done)
                await ReadNextAsync(token).ConfigureAwait(false);
            int count = Math.Min(remaining.Length, buffer.Length);
            remaining[..count].CopyTo(buffer);
            remaining = remaining[count..];
            return count;
        }
        finally { reading = false; }
    }

    private async ValueTask ReadNextAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            switch (await readFrame(token).ConfigureAwait(false))
            {
                case F.CopyData data: remaining = data.Data; break;
                case F.CopyDone: done = true; break;
                case F.CopyFail fail: failure = new CopyFailException(fail.Reason); break;
                case Messages.Frontend.Query.Flush or Sync: break;
                case null: throw new EndOfStreamException("Disconnected before CopyDone.");
                default: throw new InvalidDataException("Unexpected message during COPY FROM STDIN.");
            }
        }
        catch (Exception ex)
        {
            transportFailure = ex;
            throw;
        }
        if (failure != null)
            throw failure;
    }
}

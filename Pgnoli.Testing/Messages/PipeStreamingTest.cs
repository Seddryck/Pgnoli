using System.Buffers;
using System.Buffers.Binary;
using System.IO.Pipelines;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Server;

namespace Pgnoli.Testing.Messages;

public class PipeStreamingTest
{
    [TestCase("0000001B0003000075736572007500646174616261736500640000")]
    [TestCase("510000000D53454C454354203100")]
    public async Task EverySplitAcrossPipeReads(string hex)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var bytes = Convert.FromHexString(hex);
        var pipe = new Pipe();
        var reader = new FrontendMessageReader(pipe.Reader);
        for (int split = 1; split < bytes.Length; split++)
        {
            await pipe.Writer.WriteAsync(bytes.AsMemory(0, split), timeout.Token);
            var read = reader.ReadAsync(timeout.Token);
            Assert.That(read.IsCompleted, Is.False);
            await pipe.Writer.WriteAsync(bytes.AsMemory(split), timeout.Token);
            Assert.That((await read)!.GetBytes(), Is.EqualTo(bytes));
        }
        await pipe.Reader.CompleteAsync();
        await pipe.Writer.CompleteAsync();
    }

    [Test]
    public async Task BufferedRepliesUseTheChallengeAtReadTime()
    {
        var pipe = new Pipe();
        var reader = new FrontendMessageReader(pipe.Reader);
        await pipe.Writer.WriteAsync(Convert.FromHexString("700000000A5800FFFFFFFF700000000600FF700000000600FF"));
        await pipe.Writer.CompleteAsync();
        reader.ExpectedResponse = AuthenticationResponse.SASLInitialResponse;
        Assert.That(await reader.ReadAsync(), Is.TypeOf<SASLInitialResponse>());
        reader.ExpectedResponse = AuthenticationResponse.SASLResponse;
        Assert.That(await reader.ReadAsync(), Is.TypeOf<SASLResponse>());
        reader.ExpectedResponse = AuthenticationResponse.GSSResponse;
        Assert.That(await reader.ReadAsync(), Is.TypeOf<GSSResponse>());
        await pipe.Reader.CompleteAsync();
    }

    [Test]
    public async Task PartialTailWaitsForMoreInputAndEndsCleanly()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pipe = new Pipe();
        var reader = new FrontendMessageReader(pipe.Reader, 5);
        await pipe.Writer.WriteAsync(Convert.FromHexString("5300000004480000"));
        Assert.That(await reader.ReadAsync(timeout.Token), Is.TypeOf<Sync>());
        var next = reader.ReadAsync(timeout.Token);
        Assert.That(next.IsCompleted, Is.False);
        await pipe.Writer.WriteAsync(Convert.FromHexString("0004"));
        await pipe.Writer.CompleteAsync();
        Assert.That(await next, Is.TypeOf<Flush>());
        Assert.That(await reader.ReadAsync(timeout.Token), Is.Null);
        await pipe.Reader.CompleteAsync();
    }

    [TestCase("510000000D53", typeof(EndOfStreamException))]
    [TestCase("530000000500", typeof(MessageNotFullyConsumedException))]
    [TestCase("5300000003", typeof(MessageUnexpectedLengthException))]
    public async Task InvalidInput(string hex, Type error)
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(Convert.FromHexString(hex));
        await pipe.Writer.CompleteAsync();
        var reader = new FrontendMessageReader(pipe.Reader);
        Assert.ThrowsAsync(error, async () => await reader.ReadAsync());
        await pipe.Reader.CompleteAsync();
    }

    [Test]
    public async Task LimitRejectsHeaderWithoutWaitingForPayload()
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(Convert.FromHexString("5100000100"));
        var reader = new FrontendMessageReader(pipe.Reader, 256);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadAsync(timeout.Token));
        await pipe.Reader.CompleteAsync();
        await pipe.Writer.CompleteAsync();
    }

    [Test]
    public async Task LargeQueryAcrossSmallProducerFlushes()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 8192, resumeWriterThreshold: 4096));
        var bytes = new byte[(128 * 1024) + 6];
        bytes[0] = (byte)'Q';
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(1), bytes.Length - 1);
        bytes.AsSpan(5, bytes.Length - 6).Fill((byte)'a');
        var read = new FrontendMessageReader(pipe.Reader, bytes.Length).ReadAsync(timeout.Token);
        foreach (var chunk in bytes.Chunk(4096))
            await pipe.Writer.WriteAsync(chunk, timeout.Token);
        var query = (Query)(await read)!;
        Assert.That(query.Payload.Sql, Is.EqualTo(new string('a', bytes.Length - 6)));
        await pipe.Writer.CompleteAsync();
        await pipe.Reader.CompleteAsync();
    }

    [Test]
    public async Task CancelledReadRetainsPrefix()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pipe = new Pipe();
        var reader = new FrontendMessageReader(pipe.Reader);
        await pipe.Writer.WriteAsync(Convert.FromHexString("530000"));
        var read = reader.ReadAsync(timeout.Token);
        pipe.Reader.CancelPendingRead();
        Assert.CatchAsync<OperationCanceledException>(async () => await read);
        await pipe.Writer.WriteAsync(Convert.FromHexString("0004"));
        Assert.That(await reader.ReadAsync(timeout.Token), Is.TypeOf<Sync>());
        await pipe.Reader.CompleteAsync();
        await pipe.Writer.CompleteAsync();
    }

    [Test]
    public async Task ThresholdFlushWaitsForSlowPeer()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 10, resumeWriterThreshold: 5));
        var writer = new BackendMessageWriter(pipe.Writer, 10);
        await writer.WriteAsync(ParseComplete.Create());
        Assert.That(pipe.Reader.TryRead(out _), Is.False);
        var write = writer.WriteAsync(BindComplete.Create(), timeout.Token);
        Assert.That(write.IsCompleted, Is.False);
        var result = await pipe.Reader.ReadAsync(timeout.Token);
        Assert.That(result.Buffer.ToArray(), Is.EqualTo(Convert.FromHexString("31000000043200000004")));
        pipe.Reader.AdvanceTo(result.Buffer.End);
        await write;
        await pipe.Reader.CompleteAsync();
        await pipe.Writer.CompleteAsync();
    }

    [Test]
    public async Task CancelledWriteQueuesNothingAndPeerCompletionFailsFlush()
    {
        var pipe = new Pipe();
        var writer = new BackendMessageWriter(pipe.Writer);
        Assert.CatchAsync<OperationCanceledException>(async () =>
            await writer.WriteAsync(ParseComplete.Create(), new CancellationToken(true)));
        await writer.FlushAsync();
        Assert.That(pipe.Reader.TryRead(out _), Is.False);
        await pipe.Reader.CompleteAsync();
        await writer.WriteAsync(ParseComplete.Create());
        Assert.ThrowsAsync<IOException>(async () => await writer.FlushAsync());
        await pipe.Writer.CompleteAsync();
    }

    [Test]
    public async Task CancelPendingFlushInterruptsBackpressure()
    {
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 5, resumeWriterThreshold: 1));
        var writer = new BackendMessageWriter(pipe.Writer);
        await writer.WriteAsync(ParseComplete.Create());
        var flush = writer.FlushAsync();
        pipe.Writer.CancelPendingFlush();
        Assert.CatchAsync<OperationCanceledException>(async () => await flush);
        await pipe.Reader.CompleteAsync();
        await pipe.Writer.CompleteAsync();
    }
}

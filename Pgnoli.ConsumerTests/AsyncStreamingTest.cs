using System.Buffers;
using System.IO.Pipelines;
using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Server;

namespace Pgnoli.ConsumerTests;

public class AsyncStreamingTest
{
    private sealed record Connection(PipeReader Input, PipeWriter Output) : IDuplexPipe;

    private static async Task ServeAsync(IDuplexPipe connection,
        Func<Message, IMessageOutput, CancellationToken, ValueTask> dispatch, CancellationToken token)
    {
        var reader = new FrontendMessageReader(connection.Input);
        var writer = new BackendMessageWriter(connection.Output);
        while (await reader.ReadAsync(token) is { } message)
            await dispatch(message, writer, token);
    }

    [Test]
    public async Task BufferedRequestsReachDispatcherInOrderAndFlushAddsNoReadiness()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var input = new Pipe();
        var output = new Pipe();
        var seen = new List<Type>();
        async ValueTask Dispatch(Message message, IMessageOutput sink, CancellationToken token)
        {
            seen.Add(message.GetType());
            if (message is Parse)
                await sink.WriteAsync(ParseComplete.Create(), token);
            else if (message is Bind)
                await sink.WriteAsync(BindComplete.Create(), token);
            else if (message is Flush)
                await sink.FlushAsync(token);
        }

        var connection = new Connection(input.Reader, output.Writer);
        var server = ServeAsync(connection, Dispatch, timeout.Token);
        await input.Writer.WriteAsync(Convert.FromHexString(
            "50000000090078000000" + "420000000C0000000000000000" + "4800000004"));
        var response = output.Reader.ReadAsync(timeout.Token).AsTask();
        if (await Task.WhenAny(server, response) == server)
            await server;
        var result = await response;
        Assert.That(result.Buffer.ToArray(), Is.EqualTo(Convert.FromHexString("31000000043200000004")));
        output.Reader.AdvanceTo(result.Buffer.End);
        await input.Writer.CompleteAsync();
        await server;
        Assert.That(seen, Is.EqualTo(new[] { typeof(Parse), typeof(Bind), typeof(Flush) }));
        await connection.Input.CompleteAsync();
        await connection.Output.CompleteAsync();
        await output.Reader.CompleteAsync();
    }

    [Test]
    public async Task BufferedBatchAllocationsGrowLinearly()
    {
        await Measure(100);
        var small = await Measure(500);
        var medium = await Measure(1000);
        var large = await Measure(2000);
        TestContext.WriteLine($"Allocated bytes for 500, 1000 and 2000 frames: {small}, {medium}, {large}");
        Assert.That(medium, Is.LessThan(small * 2.5));
        Assert.That(large, Is.LessThan(medium * 2.5));
    }

    private static async Task<long> Measure(int count)
    {
        var pipe = new Pipe();
        var reader = new FrontendMessageReader(pipe.Reader);
        var sync = Convert.FromHexString("5300000004");
        for (int i = 0; i < count; i++)
            await pipe.Writer.WriteAsync(sync);
        await pipe.Writer.CompleteAsync();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < count; i++)
            _ = reader.ReadAsync().Result; // All frames are buffered on this thread.
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        await pipe.Reader.CompleteAsync();
        return allocated;
    }
}

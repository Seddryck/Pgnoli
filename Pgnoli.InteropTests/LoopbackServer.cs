using System.Net;
using System.Net.Sockets;
using Pgnoli.Messages;
using System.IO.Pipelines;
using Pgnoli.Server;
using Pgnoli.Messages.Frontend.Handshake;

namespace Pgnoli.InteropTests;

internal static class LoopbackServer
{
    public static async Task RunAsync(Func<Message, IEnumerable<Message>> respond,
        Func<int, CancellationToken, Task> client, Action<string> trace)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;

        async Task ServeAsync()
        {
            using var socket = await listener.AcceptTcpClientAsync(token);
            socket.NoDelay = true;
            var stream = socket.GetStream();
            var input = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
            var output = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
            var reader = new FrontendMessageReader(input, 65536);
            var writer = new BackendMessageWriter(output);
            try
            {
                while (await reader.ReadAsync(token) is { } request)
                {
                    trace("> " + request.GetType().Name);
                    foreach (var reply in respond(request))
                    {
                        await writer.WriteAsync(reply, token);
                        trace("< " + reply.GetType().Name);
                    }
                    await writer.FlushAsync(token);
                    if (request is Terminate)
                        return;
                }
                throw new EndOfStreamException("Disconnected without Terminate");
            }
            finally
            {
                await input.CompleteAsync();
                await output.CompleteAsync();
            }
        }

        var server = ServeAsync();
        try
        {
            var driver = client(((IPEndPoint)listener.LocalEndpoint).Port, token);
            var first = await Task.WhenAny(driver, server);
            if (!first.IsCompletedSuccessfully)
                timeout.Cancel();
            await Task.WhenAll(driver, server);
        }
        finally
        {
            timeout.Cancel();
            await server.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}

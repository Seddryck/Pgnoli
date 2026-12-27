using System.Net;
using System.Net.Sockets;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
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
            var parser = new FrontendParser();
            var buffer = new byte[65536];
            int pending = 0;
            while (true)
            {
                if (pending == buffer.Length)
                    throw new InvalidDataException("Fixture frame exceeds 64 KiB");
                int read = await stream.ReadAsync(buffer.AsMemory(pending), token);
                if (read == 0)
                    throw new EndOfStreamException("Disconnected without Terminate");
                pending += read;
                while (parser.TryParse(buffer.AsSpan(0, pending), out var request, out var consumed))
                {
                    pending -= consumed;
                    buffer.AsSpan(consumed, pending).CopyTo(buffer);
                    trace("> " + request.GetType().Name);
                    if (request is Terminate)
                        return;
                    foreach (var reply in respond(request))
                    {
                        await stream.WriteAsync(reply.GetBytes(), token);
                        trace("< " + reply.GetType().Name);
                    }
                }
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

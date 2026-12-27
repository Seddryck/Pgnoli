using System.Net;
using System.Net.Sockets;
using Pgnoli.Messages;
using System.IO.Pipelines;
using Pgnoli.Server;
using Pgnoli.Handlers;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Frontend;

namespace Pgnoli.InteropTests;

internal static class LoopbackServer
{
    private sealed class TracingOutput(IMessageOutput writer, Action<string> trace) : IMessageOutput
    {
        public async ValueTask WriteAsync(Message reply, CancellationToken token)
        {
            await writer.WriteAsync(reply, token);
            if (reply is ReadyForQuery)
                trace("state " + (char)reply.GetBytes()[5]);
            if (reply is Messages.Backend.Query.ErrorResponse { Payload.SqlState: "57014" } error)
                trace("error " + error.Payload.SqlState);
            trace("< " + reply.GetType().Name);
        }

        public ValueTask FlushAsync(CancellationToken token) => writer.FlushAsync(token);
    }

    public static async Task RunAsync(Func<IMessageOutput, FrontendMessageReader, MessageDispatcher> connect,
        Func<int, CancellationToken, Task> client, Action<string> trace, bool allowDisconnect = false)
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
            using var dispatcher = connect(new TracingOutput(new BackendMessageWriter(output), trace), reader);
            try
            {
                while (await reader.ReadAsync(token) is { } request)
                {
                    trace("> " + request.GetType().Name);
                    if (await dispatcher.DispatchAsync(request, token) == ProtocolAction.Terminate)
                        return;
                    reader.ExpectedResponse = dispatcher.ExpectedResponse ?? AuthenticationResponse.Password;
                }
                if (!allowDisconnect)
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

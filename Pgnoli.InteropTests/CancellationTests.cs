using System.Net;
using System.Net.Sockets;
using Npgsql;
using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Server;

namespace Pgnoli.InteropTests;

public class CancellationTests
{
    [Test]
    public async Task Npgsql()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        var registry = new QueryCancellationRegistry();
        using var session = new FixtureSession { Cancellations = registry };
        async Task Serve()
        {
            using var socket = await listener.AcceptTcpClientAsync(token);
            await PgConnection.RunAsync(socket.GetStream(), new() { Cancel = registry.Cancel }, session.Connect, token);
        }

        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Serve();
        var builder = new NpgsqlDataSourceBuilder(
            $"Host=127.0.0.1;Port={port};Username=fixture;Database=fixture;Pooling=false;SSL Mode=Disable;GSS Encryption Mode=Disable");
        builder.ConfigureTypeLoading(options => options.EnableTypeLoading(false));
        await using var source = builder.Build();
        await using (var connection = await source.OpenConnectionAsync(token))
        {
            var cancellation = Serve();
            await using var blocked = new NpgsqlCommand("select wait", connection);
            var pending = blocked.ExecuteNonQueryAsync(token);
            await session.Blocked.Task.WaitAsync(token);
            blocked.Cancel();
            await cancellation;
            var error = Assert.CatchAsync<OperationCanceledException>(async () => await pending);
            Assert.That(error!.InnerException, Is.TypeOf<PostgresException>());
            Assert.That(((PostgresException)error.InnerException!).SqlState, Is.EqualTo("57014"));
            await using var retry = new NpgsqlCommand("select 42", connection);
            Assert.That(await retry.ExecuteScalarAsync(token), Is.EqualTo(42));
        }
        await server;
    }
}

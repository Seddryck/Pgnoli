using Npgsql;
using NUnit.Framework;

namespace Pgnoli.InteropTests;

public class PipelineTests
{
    [Test]
    public Task Psycopg() => Verify(async (port, token) =>
        await ClientTests.Run("python", ["clients/pipeline.py", port.ToString()], token));

    [Test]
    public Task Npgsql() => Verify(async (port, token) =>
    {
        var builder = new NpgsqlDataSourceBuilder(
            $"Host=127.0.0.1;Port={port};Username=fixture;Database=fixture;Pooling=false;SSL Mode=Disable;GSS Encryption Mode=Disable");
        builder.ConfigureTypeLoading(options => options.EnableTypeLoading(false));
        await using var source = builder.Build();
        await using var connection = await source.OpenConnectionAsync(token);

        async Task Batch(bool fail)
        {
            await using var batch = connection.CreateBatch();
            batch.BatchCommands.Add(new NpgsqlBatchCommand("select 42"));
            batch.BatchCommands.Add(new NpgsqlBatchCommand(fail ? "select 1/0" : "select 43"));
            batch.BatchCommands.Add(new NpgsqlBatchCommand("select 42"));
            await using var reader = await batch.ExecuteReaderAsync(token);
            Assert.That(await reader.ReadAsync(token), Is.True);
            Assert.That(reader.GetInt32(0), Is.EqualTo(42));
            if (fail)
            {
                var error = Assert.ThrowsAsync<PostgresException>(async () => await reader.NextResultAsync(token));
                Assert.That(error!.SqlState, Is.EqualTo("22012"));
                return;
            }
            foreach (var value in new[] { 43, 42 })
            {
                Assert.That(await reader.NextResultAsync(token), Is.True);
                Assert.That(await reader.ReadAsync(token), Is.True);
                Assert.That(reader.GetInt32(0), Is.EqualTo(value));
            }
            Assert.That(await reader.NextResultAsync(token), Is.False);
        }

        await Batch(false);
        await Batch(true);
        await using var retry = new NpgsqlCommand("select 43", connection);
        Assert.That(await retry.ExecuteScalarAsync(token), Is.EqualTo(43));
    });

    private static async Task Verify(Func<int, CancellationToken, Task> client)
    {
        using var session = new FixtureSession();
        var trace = session.Trace;
        try { await LoopbackServer.RunAsync(session.Connect, client, trace.Add); }
        finally { TestContext.Out.WriteLine(string.Join(Environment.NewLine, trace)); }

        var events = trace.SkipWhile(line => line != "< ReadyForQuery").Skip(1)
            .Where(line => line is "> Execute" or "> Sync" or "< ReadyForQuery" or "< ErrorResponse" ||
                line.StartsWith("extended ", StringComparison.Ordinal))
            .Select(line => line.Split(" [")[0]);
        Assert.That(events, Is.EqualTo(new[]
        {
            "> Execute", "extended select 42", "> Execute", "extended select 43", "> Execute", "extended select 42",
            "> Sync", "< ReadyForQuery",
            "> Execute", "extended select 42", "> Execute", "extended select 1/0", "< ErrorResponse", "> Execute",
            "> Sync", "< ReadyForQuery",
            "> Execute", "extended select 43", "> Sync", "< ReadyForQuery"
        }));
    }
}

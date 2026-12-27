using Npgsql;
using NUnit.Framework;

namespace Pgnoli.InteropTests;

public partial class ClientTests
{
    [Test]
    public Task Npgsql() => Verify(ManagedClient, "extended", "Binary,Binary,Binary");

    private static async Task Verify(Func<int, CancellationToken, Task> client, string mode, params string[] formats)
    {
        using var session = new FixtureSession();
        var trace = session.Trace;
        try
        {
            await LoopbackServer.RunAsync(session.Respond, client, trace.Add);
        }
        finally
        {
            TestContext.Out.WriteLine(string.Join(Environment.NewLine, trace));
        }

        Assert.That(trace.First(), Is.EqualTo("> Startup"));
        Assert.That(trace.Last(), Is.EqualTo("> Terminate"));
        Assert.That(trace.TakeWhile(line => line != "< ReadyForQuery"), Does.Contain("< ParameterStatus"));
        Assert.That(trace[trace.IndexOf("< ReadyForQuery") - 1], Is.EqualTo("state I"));
        Assert.That(trace, Does.Contain($"{mode} select * from samples [Text,Text,Text]"));
        const string prepared = "extended select * from samples where id >= $1";
        Assert.That(trace.Where(line => line.StartsWith(prepared)),
            Is.EqualTo(formats.Select(format => $"{prepared} [{format}]")));
        Assert.That(trace.Any(line => line.StartsWith($"{mode} select * from samples where false ")), Is.True);
        var transactions = trace.SkipWhile(line => line != $"{mode} begin []")
            .TakeWhile(line => !line.Contains(" select "))
            .Where(line => line.StartsWith(mode) || line.StartsWith("state "));
        Assert.That(transactions, Is.EqualTo(new[]
        {
            $"{mode} begin []", "state T", $"{mode} commit []", "state I",
            $"{mode} begin []", "state T", $"{mode} rollback []", "state I"
        }));

        VerifyRecovery(trace, mode);
    }

    private static void VerifyRecovery(List<string> trace, string mode)
    {
        var errors = Enumerable.Range(0, trace.Count).Where(i => trace[i] == "< ErrorResponse").ToArray();
        Assert.That(errors, Has.Length.EqualTo(3));
        Assert.That(trace[errors[0] - 1], Does.StartWith("extended select 1/$1 "));
        Assert.That(trace[errors[1] - 1], Does.Contain(" select 1/"));
        Assert.That(trace[errors[2] - 1], Does.StartWith($"{mode} select 42 "));
        Assert.That(trace.Skip(errors[0]).Where(line => line.StartsWith("state ")), Is.EqualTo(new[]
        {
            "state I", "state I", // standalone error and successful follow-up
            "state T", "state E", "state E", // BEGIN, division by zero, rejected SELECT
            "state I", "state I" // transaction end and successful follow-up
        }));
        foreach (var index in errors)
        {
            string state = index == errors[0] ? "state I" : "state E";
            string[] replies = trace[index - 1].StartsWith("extended ")
                ? ["> Sync", state, "< ReadyForQuery"]
                : [state, "< ReadyForQuery"];
            Assert.That(trace.Skip(index + 1).Take(replies.Length), Is.EqualTo(replies));
        }
    }

    private static async Task ManagedClient(int port, CancellationToken token)
    {
        TestContext.Out.WriteLine(typeof(NpgsqlConnection).Assembly.FullName);
        var builder = new NpgsqlDataSourceBuilder(
            $"Host=127.0.0.1;Port={port};Username=fixture;Database=fixture;Pooling=false;SSL Mode=Disable;GSS Encryption Mode=Disable");
        builder.ConfigureTypeLoading(options => options.EnableTypeLoading(false));
        await using var source = builder.Build();
        await using var connection = await source.OpenConnectionAsync(token);
        Assert.That(connection.ServerVersion, Is.EqualTo("17.6"));

        async Task Rows(bool binary)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "select * from samples";
            cmd.AllResultTypesAreUnknown = !binary;
            if (binary)
            {
                cmd.CommandText += " where id >= $1";
                cmd.Parameters.AddWithValue(1);
            }
            await using var reader = await cmd.ExecuteReaderAsync(token);
            string?[] labels = ["café 東京", null, ""];
            decimal[] amounts = [12.345678m, -0.00001m, 3.14159m];
            for (int i = 0; i < labels.Length; i++)
            {
                Assert.That(await reader.ReadAsync(token), Is.True);
                Assert.That(binary ? reader.GetInt32(0) : int.Parse(reader.GetString(0)), Is.EqualTo(i + 1));
                Assert.That(reader.IsDBNull(1) ? null : reader.GetString(1), Is.EqualTo(labels[i]));
                Assert.That(binary ? reader.GetDecimal(2) : decimal.Parse(reader.GetString(2),
                    System.Globalization.CultureInfo.InvariantCulture), Is.EqualTo(amounts[i]));
            }
            Assert.That(await reader.ReadAsync(token), Is.False);
        }

        await Rows(false);
        await Rows(true);
        await using var command = connection.CreateCommand();
        command.CommandText = "select * from samples where false";
        await using (var empty = await command.ExecuteReaderAsync(token))
            Assert.That(await empty.ReadAsync(token), Is.False);
        foreach (var sql in new[] { "begin", "commit", "begin", "rollback" })
        {
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(token);
        }
        async Task ExpectError(string sql, string sqlState)
        {
            command.CommandText = sql;
            if (sql.Contains("$1"))
                command.Parameters.AddWithValue(0);
            try
            {
                await command.ExecuteScalarAsync(token);
                Assert.Fail($"Expected {sqlState} for {sql}");
            }
            catch (PostgresException ex)
            {
                Assert.That(ex.SqlState, Is.EqualTo(sqlState));
                Assert.That(ex.Severity, Is.EqualTo("ERROR"));
            }
            command.Parameters.Clear();
        }
        await ExpectError("select 1/$1", "22012");
        command.CommandText = "select 42";
        Assert.That(await command.ExecuteScalarAsync(token), Is.EqualTo(42));

        command.CommandText = "begin";
        await command.ExecuteNonQueryAsync(token);
        await ExpectError("select 1/$1", "22012");
        await ExpectError("select 42", "25P02");
        command.CommandText = "rollback";
        await command.ExecuteNonQueryAsync(token);
        command.CommandText = "select 42";
        Assert.That(await command.ExecuteScalarAsync(token), Is.EqualTo(42));
    }
}

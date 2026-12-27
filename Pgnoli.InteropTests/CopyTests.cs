using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Npgsql;
using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Server;

namespace Pgnoli.InteropTests;

public class CopyTests
{
    internal const string Csv = "id,name\r\n1,café\r\n2,Αθήνα\r\n3,\"two\r\nlines\"\r\n";
    private const string CsvSql = "COPY customers TO STDOUT WITH (FORMAT CSV)";
    private const string ArrowSql = "COPY customers TO STDOUT WITH (FORMAT ARROW)";

    // The interop CI matrix selects all tests named Npgsql.
    [Test]
    public async Task Npgsql()
    {
        foreach (var size in new[] { 65536, 1 })
            await VerifyAsync(false, size, false);
        foreach (var size in new[] { 200000, 65536, 97 })
            await VerifyAsync(true, size, false);
        await VerifyAsync(true, 65536, true);
    }

    private static async Task VerifyAsync(bool binary, int size, bool fail)
    {
        string sql = binary ? ArrowSql : CsvSql;
        var format = binary ? new CopyFormat(EncodingFormat.Binary, EncodingFormat.Binary)
            : new CopyFormat(EncodingFormat.Text, EncodingFormat.Text, EncodingFormat.Text);
        using var session = new FixtureSession
        {
            Copy = (command, _) => command == sql.ToLowerInvariant()
                ? CopyOutStream.Export(format, (stream, ct) => ProduceAsync(stream, binary, fail, ct), size)
                : throw new InvalidDataException(command)
        };

        await LoopbackServer.RunAsync(session.Connect, async (port, token) =>
        {
            var builder = new NpgsqlDataSourceBuilder(
                $"Host=127.0.0.1;Port={port};Username=fixture;Database=fixture;Pooling=false;SSL Mode=Disable;GSS Encryption Mode=Disable");
            builder.ConfigureTypeLoading(options => options.EnableTypeLoading(false));
            await using var source = builder.Build();
            await using var connection = await source.OpenConnectionAsync(token);
            if (binary)
                await ReadArrowAsync(connection, fail, token);
            else
            {
                using var reader = await connection.BeginTextExportAsync(sql, token);
                Assert.That(await reader.ReadToEndAsync(token), Is.EqualTo(Csv));
            }
            // Npgsql 10.0.3 closes raw COPY on a server error during the final read.
            if (fail)
            {
                Assert.That(connection.State, Is.EqualTo(System.Data.ConnectionState.Closed));
                return;
            }
            await using var next = new NpgsqlCommand("select 42", connection);
            Assert.That(await next.ExecuteScalarAsync(token), Is.EqualTo(42));
        }, session.Trace.Add, allowDisconnect: fail);
        Assert.That(session.Trace.Count(s => s == "< CopyDone"), Is.EqualTo(fail ? 0 : 1));
        Assert.That(session.Trace.Count(s => s == "< ErrorResponse"), Is.EqualTo(fail ? 1 : 0));
        AssertDataFrameCount(session.Trace.Count(s => s == "< CopyData"), binary, size);
    }

    private static void AssertDataFrameCount(int frames, bool binary, int size)
    {
        if (binary && size == 97)
            Assert.That(frames, Is.GreaterThan(1200));
        else if (binary && size == 65536)
            Assert.That(frames, Is.EqualTo(2));
        else if (!binary && size == 1)
            Assert.That(frames, Is.EqualTo(System.Text.Encoding.UTF8.GetByteCount(Csv)));
        else
            Assert.That(frames, Is.EqualTo(1));
    }

    private static async ValueTask<ulong> ProduceAsync(CopyOutStream stream, bool binary, bool fail, CancellationToken ct)
    {
        if (!binary)
        {
            foreach (var line in Csv.Split('\n').SkipLast(1))
                await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(line + "\n"), ct);
            return 3;
        }

        await WriteArrowAsync(stream, ct);
        if (fail)
        {
            await stream.FlushAsync(ct);
            throw new IOException("failure after Arrow EOS");
        }
        return 30000;
    }

    private static async Task ReadArrowAsync(NpgsqlConnection connection, bool fail, CancellationToken token)
    {
        await using var raw = await connection.BeginRawBinaryCopyAsync(ArrowSql, token);
        await VerifyBatchesAsync(raw, token);
        try
        {
            Assert.That(await raw.ReadAsync(new byte[1], token), Is.Zero);
            Assert.That(fail, Is.False, "Expected a late server error");
        }
        catch (PostgresException ex) when (fail)
        {
            Assert.That(ex.SqlState, Is.EqualTo("XX000"));
        }
    }

    internal static async Task WriteArrowAsync(Stream stream, CancellationToken ct)
    {
        var schema = new Schema.Builder().Field(f => f.Name("id").DataType(Int32Type.Default).Nullable(false)).Build();
        using var writer = new ArrowStreamWriter(stream, schema, leaveOpen: true);
        for (int i = 0; i < 3; i++)
        {
            var values = new Int32Array.Builder().AppendRange(Enumerable.Range(i * 10000, 10000)).Build();
            using var batch = new RecordBatch(schema, new[] { values }, 10000);
            await writer.WriteRecordBatchAsync(batch, ct);
        }
        await writer.WriteEndAsync(ct);
    }

    internal static async Task VerifyBatchesAsync(Stream raw, CancellationToken token)
    {
        using var reader = new ArrowStreamReader(raw, leaveOpen: true);
        for (int i = 0; i < 3; i++)
        {
            using var batch = await reader.ReadNextRecordBatchAsync(token);
            Assert.That(batch.Length, Is.EqualTo(10000));
            Assert.That(batch.Schema.FieldsList.Count, Is.EqualTo(1));
            var field = batch.Schema.GetFieldByIndex(0);
            Assert.That(field.Name, Is.EqualTo("id"));
            Assert.That(field.DataType, Is.TypeOf<Int32Type>());
            Assert.That(field.IsNullable, Is.False);
            var values = (Int32Array)batch.Column(0);
            Assert.That(values.NullCount, Is.Zero);
            Assert.That(values.Values.ToArray(), Is.EqualTo(Enumerable.Range(i * 10000, 10000)));
        }
        Assert.That(await reader.ReadNextRecordBatchAsync(token), Is.Null);
    }
}

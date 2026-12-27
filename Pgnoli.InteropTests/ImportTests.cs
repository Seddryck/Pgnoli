using System.Text;
using Npgsql;
using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend.Copy;
using Pgnoli.Server;

namespace Pgnoli.InteropTests;

public class ImportTests
{
    private const string CsvSql = "COPY customers FROM STDIN WITH (FORMAT CSV, HEADER TRUE)";
    private const string ArrowSql = "COPY customers FROM STDIN WITH (FORMAT ARROW)";
    private static readonly string LargeCsv = $"id,name\r\n1,\"{new string('x', 40000)}\"\r\n";

    private sealed class Upload
    {
        public List<byte> Bytes { get; } = new();
        public int DataFrames { get; private set; }
        public string? Failure { get; private set; }
        public bool Processed { get; private set; }

        public QueryResult Start(string sql, FrontendMessageReader reader)
        {
            bool binary = sql == ArrowSql.ToLowerInvariant();
            if (!binary && sql != CsvSql.ToLowerInvariant())
                throw new InvalidDataException(sql);
            var format = binary ? new CopyFormat(EncodingFormat.Binary, EncodingFormat.Binary)
                : new CopyFormat(EncodingFormat.Text, EncodingFormat.Text, EncodingFormat.Text);
            return CopyInStream.Import(format, async token =>
            {
                var message = await reader.ReadAsync(token);
                if (message is CopyData data && !data.Data.IsEmpty)
                {
                    Bytes.AddRange(data.Data.ToArray());
                    DataFrames++;
                }
                if (message is CopyFail fail)
                    Failure = fail.Reason;
                return message;
            }, async (stream, token) =>
            {
                if (binary)
                    await CopyTests.VerifyBatchesAsync(stream, token);
                else
                {
                    using var csv = new MemoryStream();
                    await stream.CopyToAsync(csv, token);
                    Assert.That(csv.ToArray(), Is.EqualTo(Bytes));
                }
                Processed = true;
                return binary ? 30000UL : Bytes.Count > 40000 ? 1UL : 3UL;
            });
        }
    }

    [Test]
    public async Task Npgsql()
    {
        var uploads = new List<Upload>();
        using var session = new FixtureSession
        {
            Copy = (sql, input) =>
            {
                var upload = new Upload();
                uploads.Add(upload);
                return upload.Start(sql, input);
            }
        };
        using var ipc = new MemoryStream();
        await CopyTests.WriteArrowAsync(ipc, CancellationToken.None);
        var bytes = ipc.ToArray();
        await LoopbackServer.RunAsync(session.Connect, (port, token) => SendAsync(port, bytes, token), session.Trace.Add);
        Assert.That(uploads, Has.Count.EqualTo(7));
        Assert.That(uploads[0].Bytes, Is.EqualTo(Encoding.UTF8.GetBytes(CopyTests.Csv)));
        Assert.That(uploads[1].Bytes, Is.EqualTo(Encoding.UTF8.GetBytes(LargeCsv)));
        Assert.That(uploads[1].DataFrames, Is.GreaterThan(1));
        Assert.That(uploads[2].Bytes, Is.EqualTo(bytes));
        Assert.That(uploads[3].Bytes, Is.EqualTo(bytes));
        Assert.That(uploads[3].DataFrames, Is.GreaterThan(1200));
        foreach (var cancelled in uploads.Skip(4).Take(2))
        {
            Assert.That(cancelled.Bytes, Is.Not.Empty);
            Assert.That(cancelled.Failure, Is.Not.Null);
        }
        Assert.That(uploads[6].Bytes, Is.EqualTo(Encoding.UTF8.GetBytes(CopyTests.Csv)));
        Assert.That(uploads.Select(u => u.Processed), Is.EqualTo(new[] { true, true, true, true, false, false, true }));
        Assert.That(session.Trace.Count(s => s == "error 57014"), Is.EqualTo(2));
        Assert.That(session.Trace.Count(s => s == "< CommandComplete"), Is.EqualTo(5));
        Assert.That(session.Trace.Count(s => s == "< ReadyForQuery"), Is.EqualTo(8));
    }

    private static async Task SendAsync(int port, byte[] bytes, CancellationToken token)
    {
        var builder = new NpgsqlDataSourceBuilder(
            $"Host=127.0.0.1;Port={port};Username=fixture;Database=fixture;Pooling=false;SSL Mode=Disable;GSS Encryption Mode=Disable");
        builder.ConfigureTypeLoading(options => options.EnableTypeLoading(false));
        await using var source = builder.Build();
        await using var connection = await source.OpenConnectionAsync(token);
        await WriteCsvAsync(connection, CopyTests.Csv, token);
        await WriteCsvAsync(connection, LargeCsv, token);
        await using (var raw = await connection.BeginRawBinaryCopyAsync(ArrowSql, token))
            await CopyTests.WriteArrowAsync(raw, token);
        await using (var raw = await connection.BeginRawBinaryCopyAsync(ArrowSql, token))
        {
            for (int i = 0; i < bytes.Length; i += 97)
            {
                await raw.WriteAsync(bytes.AsMemory(i, Math.Min(97, bytes.Length - i)), token);
                await raw.FlushAsync(token);
            }
        }
        await using (var raw = await connection.BeginRawBinaryCopyAsync(ArrowSql, token))
        {
            await raw.WriteAsync(bytes.AsMemory(0, 97), token);
            await raw.FlushAsync(token);
            await raw.CancelAsync();
        }
        var text = await connection.BeginTextImportAsync(CsvSql, token);
        await text.WriteAsync("partial".AsMemory(), token);
        await text.FlushAsync(token);
        await text.CancelAsync();
        // CancelAsync closes the raw stream. Npgsql 10.0.3's text writer flushes it again on disposal.
        try { await text.DisposeAsync(); }
        catch (ObjectDisposedException ex) when (ex.ObjectName == nameof(NpgsqlRawCopyStream)) { }
        await WriteCsvAsync(connection, CopyTests.Csv, token);
    }

    private static async Task WriteCsvAsync(NpgsqlConnection connection, string csv, CancellationToken token)
    {
        await using var text = await connection.BeginTextImportAsync(CsvSql, token);
        await text.WriteAsync(csv.AsMemory(), token);
    }
}

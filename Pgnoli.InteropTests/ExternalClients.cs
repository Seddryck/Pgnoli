using System.Diagnostics;
using System.Text;
using NUnit.Framework;

namespace Pgnoli.InteropTests;

public partial class ClientTests
{
    [Test]
    public Task Psycopg() => Verify(async (port, token) =>
        await Run("python", ["clients/fixture.py", port.ToString()], token), "simple", "Binary,Binary,Binary");

    [Test]
    public Task PgJdbc() => Verify(async (port, token) =>
    {
        var jar = Environment.GetEnvironmentVariable("PGJDBC_JAR")
            ?? throw new InvalidOperationException("Set PGJDBC_JAR to the absolute driver path");
        await Run("java", ["-cp", jar, "clients/Fixture.java", port.ToString()], token);
    }, "simple", "Text,Text,Text", "Binary,Text,Binary");

    [Test]
    public Task Psql() => Verify(async (port, token) =>
    {
        var version = await Run("psql", ["--version"], token);
        Assert.That(version.Output, Does.Contain(" 17.6"));
        var result = await Run("psql", ["-X", "-w", "-A", "-t", "-P", "null=<null>",
            "-d", $"host=127.0.0.1 port={port} user=fixture dbname=fixture sslmode=disable gssencmode=disable"],
            token, """
            \set VERBOSITY verbose
            \set ON_ERROR_STOP on
            \echo :SERVER_VERSION_NUM
            select * from samples;
            select * from samples where id >= $1
            \bind 1
            \g
            select * from samples where false;
            \echo :ROW_COUNT
            begin;
            commit;
            begin;
            rollback;
            \set ON_ERROR_STOP off
            select 1/$1
            \bind 0
            \g
            \echo :SQLSTATE
            \set ON_ERROR_STOP on
            select 42;
            begin;
            \set ON_ERROR_STOP off
            select 1/0;
            \echo :SQLSTATE
            select 42;
            \echo :SQLSTATE
            \set ON_ERROR_STOP on
            rollback;
            select 42;
            """);
        const string rows = "1|café 東京|12.345678\n2|<null>|-0.00001\n3||3.14159\n";
        Assert.That(result.Output, Is.EqualTo($"170006\n{rows}{rows}0\nBEGIN\nCOMMIT\nBEGIN\nROLLBACK\n22012\n42" +
            "\nBEGIN\n22012\n25P02\nROLLBACK\n42"));
        Assert.That(result.Error, Does.Match(@"ERROR:\s+22012: division by zero"));
        Assert.That(result.Error, Does.Match(@"ERROR:\s+25P02: current transaction is aborted"));
    }, "simple", "Text,Text,Text");

    internal static async Task<(string Output, string Error)> Run(string program, string[] arguments,
        CancellationToken token, string? input = null)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = TestContext.CurrentContext.TestDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };
        start.Environment["PGCLIENTENCODING"] = "UTF8";
        start.Environment.Remove("PYTHONOPTIMIZE");
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            if (input != null)
                await process.StandardInput.WriteLineAsync(input.AsMemory(), token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(token);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            TestContext.Out.WriteLine(await output);
            TestContext.Out.WriteLine(await error);
        }
        Assert.That(process.ExitCode, Is.Zero, program);
        return ((await output).ReplaceLineEndings("\n").Trim(), (await error).Trim());
    }
}

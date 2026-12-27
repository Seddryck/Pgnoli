using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Server;

namespace Pgnoli.ConsumerTests;

public class StartupFlowTest
{
    private sealed class Duplex : MemoryStream
    {
        private readonly MemoryStream input;
        public Duplex(byte[] bytes) => input = new(bytes);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
            => input.ReadAsync(buffer[..Math.Min(1, buffer.Length)], token);
    }

    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token)
        {
            Assert.That(session.ProtocolVersion, Is.EqualTo(new Version(3, 0)));
            return new(AuthenticationResult.Accept());
        }
    }

    private const string Ssl = "0000000804D2162F", Gss = "0000000804D21630";
    private const string Ready = "5200000008000000005A0000000549";

    private static async Task<string> Exchange(string prefix, PgTransportOptions? options = null, Startup? startup = null)
    {
        var bytes = (startup ?? Startup.Message("u", "d").Build()).GetBytes();
        using var stream = new Duplex(Convert.FromHexString(prefix).Concat(bytes).Concat(Convert.FromHexString("5800000004")).ToArray());
        await PgConnection.RunAsync(stream, options ?? new(), (writer, _) => new(writer, authentication: new Login()));
        return Convert.ToHexString(stream.ToArray());
    }

    [Test]
    public void ConfigureProtocolVersions()
    {
        // sample:protocol-versions
        using var legacy = new ProtocolStateMachine(); // ProtocolVersions.V3_0
        using var strict = new ProtocolStateMachine(ProtocolVersions.V3_2);
        using var flexible = new ProtocolStateMachine(ProtocolVersions.Both);

        var request = Startup.Message("3.2", "u", "d").Build();
        var downgrade = legacy.Receive(request);
        var accepted = flexible.Receive(request);
        var refused = strict.Receive(Startup.Message("3.0", "u", "d").Build());
        // end-sample
        Assert.That(downgrade.Frames.Single().GetBytes(), Is.EqualTo(Convert.FromHexString("760000000C0003000000000000")));
        Assert.That(accepted.Action, Is.EqualTo(ProtocolAction.Authenticate));
        Assert.That(flexible.Session!.ProtocolVersion, Is.EqualTo(new Version(3, 2)));
        Assert.That(refused.Action, Is.EqualTo(ProtocolAction.Terminate));
    }

    [TestCase(Ssl + Gss)]
    [TestCase(Gss + Ssl)]
    public async Task FragmentedFallback(string prefix)
        => Assert.That(await Exchange(prefix), Is.EqualTo("4E4E" + Ready));

    [Test]
    public async Task DowngradeAndOptionBeforeLogin()
    {
        var startup = Startup.Message("3.2", "u", "d").WithOption("_pq_.x", "1")
            .WithOption("application_name", "test").Build();
        Assert.That(await Exchange("", startup: startup), Is.EqualTo("760000001300030000000000015F70715F2E7800" + Ready));
        Assert.That(await Exchange("", startup: Startup.Message("4.0", "u", "d").Build()), Does.StartWith("45"));
        Assert.That(await Exchange("", new() { RequireEncryption = true }), Does.StartWith("45"));
    }

    [TestCase("16")]
    [TestCase(Gss + "16")]
    public void RejectsDirectTlsOutsideInitialOptIn(string prefix)
        => Assert.ThrowsAsync<InvalidDataException>(() => Exchange(prefix, new()
        {
            AllowDirectTls = prefix.Length > 2,
            Tls = () => throw new AssertionException("Unexpected TLS handshake")
        }));

    [Test]
    public async Task GssHandoffAndCancel()
    {
        bool called = false;
        var options = new PgTransportOptions
        {
            RequireEncryption = true,
            UpgradeGssAsync = (stream, _) => new(stream),
            Cancel = request => called = request.Payload.ProcessId == 1
        };
        Assert.That(await Exchange(Gss + "0000001004D2162E0000000100000002", options), Is.EqualTo("47"));
        Assert.That(called, Is.True);
        Assert.ThrowsAsync<InvalidDataException>(() => Exchange(Gss + Ssl, options));
        Assert.ThrowsAsync<InvalidDataException>(() => Exchange(Ssl + Ssl));
        Assert.ThrowsAsync<IOException>(() => Exchange(Gss, new()
        {
            UpgradeGssAsync = (_, _) => throw new IOException()
        }));
    }
}

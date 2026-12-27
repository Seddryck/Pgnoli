using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NUnit.Framework;
using Pgnoli.Server;
using Pgnoli.Messages;
using Pgnoli.Handlers;

namespace Pgnoli.InteropTests;

public partial class ClientTests
{
    [TestCase(ProtocolVersions.Both, "3.0", "3.2", "3.2")]
    [TestCase(ProtocolVersions.Both, "3.0", "3.0", "3.0")]
    [TestCase(ProtocolVersions.V3_0, "3.0", "3.2", "3.0")]
    [TestCase(ProtocolVersions.V3_2, "3.0", "3.0", "reject")]
    [TestCase(ProtocolVersions.V3_2, "3.2", "3.2", "3.2")]
    public async Task LibpqVersions(ProtocolVersions policy, string min, string max, string expected)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        async Task Serve()
        {
            using var socket = await listener.AcceptTcpClientAsync(token);
            var registry = new QueryCancellationRegistry();
            using var session = new FixtureSession { Versions = policy, Cancellations = registry };
            var transport = new PgTransportOptions { Cancel = registry.Cancel };
            var connection = PgConnection.RunAsync(socket.GetStream(), transport, session.Connect, token);
            if (expected == "3.2")
            {
                // Wait for execution before accepting the second connection, even if it is already queued.
                await session.Blocked.Task.WaitAsync(token);
                using var cancel = await listener.AcceptTcpClientAsync(token);
                await PgConnection.RunAsync(cancel.GetStream(), transport, session.Connect, token);
            }
            await connection;
        }
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await Task.WhenAll(Serve(), Run("python", ["clients/versions.py", port.ToString(), min, max, expected], token));
    }

    [TestCase("postgres")]
    [TestCase("direct")]
    [TestCase("missing")]
    [TestCase("wrong")]
    public async Task LibpqTls(string negotiation)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        // Windows Schannel needs a key container for server credentials.
        using var cert = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token = timeout.Token;
        async Task Serve()
        {
            using var socket = await listener.AcceptTcpClientAsync(token);
            using var session = new FixtureSession();
            await PgConnection.RunAsync(socket.GetStream(), new()
            {
                RequireEncryption = true, AllowDirectTls = true,
                Tls = () => new() { ServerCertificate = cert }
            }, session.Connect, token);
        }

        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serving = Serve();
        if (negotiation is "missing" or "wrong")
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, token);
            using var tls = new System.Net.Security.SslStream(client.GetStream(), false, (_, _, _, _) => true);
            try
            {
                await tls.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions
                {
                    TargetHost = "localhost",
                    ApplicationProtocols = negotiation == "missing" ? null : new() { new("http/1.1") }
                }, token);
            }
            catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException) { }
            Assert.CatchAsync<System.Security.Authentication.AuthenticationException>(() => serving);
            return;
        }
        await Task.WhenAll(serving, Run("python", ["clients/startup.py", port.ToString(), negotiation], token));
    }
}

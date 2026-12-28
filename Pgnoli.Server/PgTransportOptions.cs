using System.Net.Security;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend.Handshake;

namespace Pgnoli.Server;

/// <summary>Host policy for the stream overload of PgConnection.RunAsync.</summary>
public sealed class PgTransportOptions
{
    public PgMessageRegistry Messages { get; init; } = PgMessageRegistry.Default;
    public bool RequireEncryption { get; init; }
    public bool AllowDirectTls { get; init; }
    /// <summary>Return fresh options for each handshake. Direct TLS requires PostgreSQL ALPN.</summary>
    public Func<SslServerAuthenticationOptions>? Tls { get; init; }
    /// <summary>Authenticate and return a protected duplex stream. Leave the input open.</summary>
    public Func<Stream, CancellationToken, ValueTask<Stream>>? UpgradeGssAsync { get; init; }
    public Action<CancelRequest>? Cancel { get; init; }
}

using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Net.Security;
using System.Security.Authentication;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;

namespace Pgnoli.Server;

public static partial class PgConnection
{
    private static readonly SslApplicationProtocol PostgreSql = new("postgresql");

    /// <summary>Run one connection. The caller must close the original stream on every exit.</summary>
    public static async Task RunAsync(Stream stream, PgTransportOptions options,
        Func<IMessageOutput, FrontendMessageReader, MessageDispatcher> connect, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(connect);
        await using var transport = new StartupTransport(stream, options);
        var packet = await transport.ReadAsync(token);
        if (packet == null) return;

        bool allowed = !options.RequireEncryption || transport.IsEncrypted;
        if (packet is CancelRequest cancel)
        {
            if (allowed) options.Cancel?.Invoke(cancel);
            return;
        }
        if (!allowed)
        {
            await stream.WriteAsync(ErrorResponse.Fatal("28000", "Encryption required").Build().GetBytes(), token);
            await stream.FlushAsync(token);
            return;
        }

        await StartSessionAsync(transport.Current, packet, options.Messages, connect, token);
    }

    private sealed class StartupTransport : IAsyncDisposable
    {
        private readonly Stream stream;
        private readonly PgTransportOptions options;
        private Stream? protectedStream;
        private bool sslRequested, gssRequested;

        internal StartupTransport(Stream stream, PgTransportOptions options)
            => (this.stream, this.options) = (stream, options);

        internal Stream Current => protectedStream ?? stream;
        internal bool IsEncrypted => protectedStream != null;

        internal async Task<Message?> ReadAsync(CancellationToken token)
        {
            var header = new byte[4];
            // Avoid reading ahead across a transport change.
            while (await Current.ReadAsync(header.AsMemory(0, 1), token) != 0)
            {
                if (header[0] == 0x16)
                {
                    if (sslRequested || gssRequested || !options.AllowDirectTls || options.Tls == null)
                        throw new InvalidDataException("Unexpected direct TLS handshake.");
                    sslRequested = true;
                    protectedStream = await EncryptAsync(new PrefixedStream(stream, header[0]), options.Tls(), true, token);
                    continue;
                }

                var packet = await ReadStartupPacketAsync(Current, header, options.Messages, token);
                if (packet is not (SslRequest or GSSENCRequest)) return packet;
                await RequestEncryptionAsync(packet is SslRequest, token);
            }
            return null;
        }

        private async Task RequestEncryptionAsync(bool tls, CancellationToken token)
        {
            if (IsEncrypted || (tls ? sslRequested : gssRequested))
                throw new InvalidDataException("Repeated or nested encryption request.");
            sslRequested |= tls;
            gssRequested |= !tls;
            protectedStream = await NegotiateEncryptionAsync(stream, options, tls, token);
        }

        public ValueTask DisposeAsync()
            => protectedStream != null && protectedStream != stream ? protectedStream.DisposeAsync() : default;
    }

    private static async Task<Message> ReadStartupPacketAsync(Stream stream, byte[] header, PgMessageRegistry registry, CancellationToken token)
    {
        await FillAsync(stream, header.AsMemory(1), token);
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length is < 8 or > 10004)
            throw new InvalidDataException("Invalid PostgreSQL startup length.");
        var bytes = new byte[length];
        header.CopyTo(bytes, 0);
        await FillAsync(stream, bytes.AsMemory(4), token);
        return new FrontendParser(registry).Parse(bytes, 0, out _);
    }

    private static async Task<Stream?> NegotiateEncryptionAsync(Stream stream, PgTransportOptions options,
        bool tls, CancellationToken token)
    {
        char reply = tls
            ? (options.Tls == null ? 'N' : 'S')
            : (options.UpgradeGssAsync == null ? 'N' : 'G');
        await stream.WriteAsync(new byte[] { (byte)reply }, token);
        await stream.FlushAsync(token);
        if (reply == 'N') return null;
        if (reply == 'S') return await EncryptAsync(stream, options.Tls!(), false, token);
        return await options.UpgradeGssAsync!(stream, token)
            ?? throw new AuthenticationException("GSS encryption failed.");
    }

    private static async Task StartSessionAsync(Stream stream, Message packet, PgMessageRegistry registry,
        Func<IMessageOutput, FrontendMessageReader, MessageDispatcher> connect, CancellationToken token)
    {
        var input = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
        var output = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
        try
        {
            var reader = new FrontendMessageReader(input, registry);
            await RunSessionAsync(reader, connect(new BackendMessageWriter(output), reader), packet, token);
        }
        finally
        {
            await input.CompleteAsync();
            await output.CompleteAsync();
        }
    }

    private static async Task FillAsync(Stream stream, Memory<byte> buffer, CancellationToken token)
    {
        while (!buffer.IsEmpty)
        {
            int read = await stream.ReadAsync(buffer, token);
            if (read == 0) throw new EndOfStreamException("Truncated startup packet.");
            buffer = buffer[read..];
        }
    }

    private static async Task<SslStream> EncryptAsync(Stream stream, SslServerAuthenticationOptions settings,
        bool direct, CancellationToken token)
    {
        var tls = new SslStream(stream, leaveInnerStreamOpen: true);
        try
        {
            if (direct) settings.ApplicationProtocols = new() { PostgreSql };
            await tls.AuthenticateAsServerAsync(settings, token);
            if (direct && tls.NegotiatedApplicationProtocol != PostgreSql)
                throw new AuthenticationException("Direct TLS requires postgresql ALPN.");
            return tls;
        }
        catch
        {
            await tls.DisposeAsync();
            throw;
        }
    }

    // Replay the TLS record byte consumed while distinguishing direct TLS from startup.
    private sealed class PrefixedStream : Stream
    {
        private readonly Stream inner;
        private int first;
        internal PrefixedStream(Stream inner, byte prefix) => (this.inner, first) = (inner, prefix);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (first < 0 || buffer.IsEmpty) return inner.ReadAsync(buffer, token);
            buffer.Span[0] = (byte)first;
            first = -1;
            return new(1);
        }
        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
            => inner.WriteAsync(buffer, token);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Flush() => inner.Flush();
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

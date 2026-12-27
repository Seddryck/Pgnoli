using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Pgnoli.Messages.Frontend;

public enum AuthenticationResponse { Password, GSSResponse, SASLInitialResponse, SASLResponse }

/// <summary>Reads one PostgreSQL client frame at a time, including untagged startup packets.</summary>
public class FrontendParser
{
    /// <summary>Interpret tag p according to the outstanding challenge on this connection.</summary>
    public AuthenticationResponse ExpectedResponse { get; set; }

    /// <summary>Read a complete frame at the given offset. Use TryParse for incremental reads.</summary>
    /// <param name="bytes">Input containing at least one complete frame.</param>
    /// <param name="start">Zero-based byte offset of the frame.</param>
    /// <param name="length">Number of bytes consumed, including any tag.</param>
    /// <returns>An independent snapshot of the first frame.</returns>
    /// <exception cref="ArgumentNullException">The input array is null.</exception>
    /// <exception cref="MessageUnexpectedLengthException">The declared length is invalid or the payload is incomplete.</exception>
    public Message Parse(byte[] bytes, int start, out int length)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var input = bytes.AsSpan(start);
        if (TryParse(input, out var message, out length))
            return message;
        Telemetry.Error("parse");
        if (input.IsEmpty)
            throw new BufferEmptyException();

        var prefix = input[0] == 0 ? 0 : 1;
        if (input.Length < prefix + sizeof(int))
            throw new BufferOverflowException(input.Length, prefix, sizeof(int));
        throw new MessageUnexpectedLengthException(typeof(Message),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(input[prefix..]), input.Length - prefix);
    }

    /// <summary>Returns false with zero consumed bytes for incomplete input. Malformed frames throw.</summary>
    /// <param name="input">Pending bytes from one connection.</param>
    /// <param name="message">The decoded snapshot or null for a partial frame.</param>
    /// <param name="consumed">Byte count to discard from the start of the input.</param>
    /// <returns>True when a complete message was decoded.</returns>
    public bool TryParse(ReadOnlySpan<byte> input, [NotNullWhen(true)] out Message? message, out int consumed)
    {
        message = null;
        consumed = 0;
        if (input.IsEmpty)
            return false;
        int prefix = input[0] == 0 ? 0 : 1;
        Message result;
        try
        {
            if (!new MessageReader(input).TryGetFrameLength(prefix, out int length))
                return false;

            result = DecodeFrame(input[..length]);
        }
        catch
        {
            Telemetry.Error("parse");
            throw;
        }
        consumed = result.Read();
        message = result;
        return true;
    }

    /// <summary>Reads one owned frame from segmented input. Incomplete input consumes zero bytes.</summary>
    /// <exception cref="InvalidDataException">The header declares more than maxFrameBytes including the tag.</exception>
    public bool TryParse(ReadOnlySequence<byte> input, [NotNullWhen(true)] out Message? message,
        out int consumed, int maxFrameBytes = int.MaxValue)
    {
        message = null;
        consumed = 0;
        if (maxFrameBytes < sizeof(int))
            throw new ArgumentOutOfRangeException(nameof(maxFrameBytes));
        if (input.Length < sizeof(int))
            return false;

        Span<byte> header = stackalloc byte[sizeof(int) + 1];
        var size = (int)Math.Min(input.Length, header.Length);
        input.Slice(0, size).CopyTo(header);
        int prefix = header[0] == 0 ? 0 : 1;
        if (size < prefix + sizeof(int))
            return false;
        int length;
        try
        {
            length = new MessageReader(header[..size]).GetFrameLength(prefix);
            if (length > maxFrameBytes)
                throw new InvalidDataException($"Frame of {length} bytes exceeds the {maxFrameBytes} byte limit.");
        }
        catch
        {
            Telemetry.Error("parse");
            throw;
        }
        if (input.Length < length)
            return false;

        if (input.FirstSpan.Length >= length)
            return TryParse(input.FirstSpan[..length], out message, out consumed);

        // The span decoder snapshots its input before this temporary buffer is returned.
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            input.Slice(0, length).CopyTo(buffer);
            return TryParse(buffer.AsSpan(0, length), out message, out consumed);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    protected Message Decode(byte[] bytes) => DecodeFrame(bytes);

    private Message DecodeFrame(ReadOnlySpan<byte> bytes)
    {
        var code = (char)bytes[0];
        return code switch
        {
            '\0'                            => new MessageReader(bytes).ReadDiscriminator(0) switch
            {
                Handshake.CancelRequest.RequestCode => new Handshake.CancelRequest(bytes),
                Handshake.SslRequest.RequestCode => new Handshake.SslRequest(bytes),
                Handshake.GSSENCRequest.RequestCode => new Handshake.GSSENCRequest(bytes),
                int version when version >> 16 is > 0 and < 1234 => new Handshake.Startup(bytes),
                int request => throw new MessageUnexpectedCodeException("startup request or protocol version", request),
            },
            Authentication.Password.Code    => ExpectedResponse switch
            {
                AuthenticationResponse.Password => new Authentication.Password(bytes),
                AuthenticationResponse.GSSResponse => new Authentication.GSSResponse(bytes),
                AuthenticationResponse.SASLInitialResponse => new Authentication.SASLInitialResponse(bytes),
                AuthenticationResponse.SASLResponse => new Authentication.SASLResponse(bytes),
                _ => throw new InvalidOperationException("Unknown authentication response.")
            },
            Copy.CopyData.Code              => new Copy.CopyData(bytes),
            Copy.CopyDone.Code              => new Copy.CopyDone(bytes),
            Copy.CopyFail.Code              => new Copy.CopyFail(bytes),
            Query.Bind.Code                 => new Query.Bind(bytes),
            Query.Close.Code                => new Query.Close(bytes),
            Query.Describe.Code             => new Query.Describe(bytes),
            Query.Execute.Code              => new Query.Execute(bytes),
            Query.Parse.Code                => new Query.Parse(bytes),
            Query.Flush.Code                => new Query.Flush(bytes),
            Query.Sync.Code                 => new Query.Sync(bytes),
            Query.Query.Code                => new Query.Query(bytes),
            Handshake.Terminate.Code        => new Handshake.Terminate(bytes),
            _ => throw new MessageUnexpectedCodeException(code, bytes.ToArray()),
        };
    }
}

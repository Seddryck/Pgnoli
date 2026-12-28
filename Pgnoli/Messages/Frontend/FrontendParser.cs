using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Pgnoli.Messages.Frontend;

public enum AuthenticationResponse { Password, GSSResponse, SASLInitialResponse, SASLResponse }

/// <summary>Per-connection selectors for the next frontend frame.</summary>
public readonly record struct FrontendDecodeContext(ProtocolPhase Phase, AuthenticationResponse ExpectedResponse);

/// <summary>Reads one PostgreSQL client frame at a time, including untagged startup packets.</summary>
public class FrontendParser
{
    private readonly PgMessageRegistry registry;

    public FrontendParser() => registry = PgMessageRegistry.Default;

    public FrontendParser(PgMessageRegistry registry)
        => this.registry = (registry ?? throw new ArgumentNullException(nameof(registry))).Freeze();

    public FrontendDecodeContext Context { get; set; }

    /// <summary>Interpret tag p according to the outstanding challenge on this connection.</summary>
    public AuthenticationResponse ExpectedResponse
    {
        get => Context.ExpectedResponse;
        set => Context = Context with { ExpectedResponse = value };
    }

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
        => registry.TryParse(input, Context, null, out message, out consumed);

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

    protected Message Decode(byte[] bytes) => Parse(bytes, 0, out _);
}

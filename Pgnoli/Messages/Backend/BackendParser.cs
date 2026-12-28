using System.Diagnostics.CodeAnalysis;

namespace Pgnoli.Messages.Backend;

/// <summary>Reads one tagged server frame at a time for a single connection.</summary>
/// <remarks>The caller maintains the current result schema and connection settings.</remarks>
public sealed class BackendParser
{
    private readonly PgMessageRegistry registry;
    internal IMessageContext Context { get; }

    private Query.DataRowSerializer? rows;

    internal Query.DataRowSerializer GetRowSerializer()
    {
        var fields = Context.FieldDescriptions;
        var settings = Context.TypeHandlerFactory;
        if (rows == null || !rows.Matches(fields, settings))
            rows = new Query.DataRowSerializer(fields, settings);
        return rows;
    }

    /// <summary>Use the supplied context for row descriptions and data rows.</summary>
    public BackendParser(IMessageContext context)
        : this(context, PgMessageRegistry.Default) { }

    public BackendParser(IMessageContext context, PgMessageRegistry registry)
    {
        Context = context ?? throw new ArgumentNullException(nameof(context));
        this.registry = (registry ?? throw new ArgumentNullException(nameof(registry))).Freeze();
    }

    /// <summary>Read the first complete frame at offset zero.</summary>
    public Message Parse(byte[] bytes) => Parse(bytes, 0, out _);

    /// <summary>Read a complete frame at the given offset. Use TryParse for incremental reads.</summary>
    /// <param name="bytes">Input containing at least one complete frame.</param>
    /// <param name="start">Zero-based byte offset of the frame.</param>
    /// <param name="length">Number of bytes consumed, including the tag.</param>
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

        const int prefix = 1;
        if (input.Length < prefix + sizeof(int))
            throw new BufferOverflowException(input.Length, prefix, sizeof(int));
        throw new MessageUnexpectedLengthException(typeof(Message),
            System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(input[prefix..]), input.Length - prefix);
    }

    /// <summary>Returns false with zero consumed bytes for incomplete input. Malformed or unsupported frames throw.</summary>
    /// <param name="input">Pending bytes from one connection.</param>
    /// <param name="message">The decoded snapshot or null for a partial frame.</param>
    /// <param name="consumed">Byte count to discard from the start of the input.</param>
    /// <returns>True when a complete message was decoded.</returns>
    public bool TryParse(ReadOnlySpan<byte> input, [NotNullWhen(true)] out Message? message, out int consumed)
        => registry.TryParse(input, default, this, out message, out consumed);
}

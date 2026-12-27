using System.Buffers.Binary;
using Pgnoli.Messages;

namespace Pgnoli;

/// <summary>A bounded view over caller-owned input. Never retained by a parsed message.</summary>
internal readonly ref struct MessageReader
{
    private readonly ReadOnlySpan<byte> source;

    internal MessageReader(ReadOnlySpan<byte> source) => this.source = source;

    internal ReadOnlySpan<byte> Slice(int position, int size)
    {
        if ((uint)position > source.Length || (uint)size > source.Length - position)
            throw new BufferOverflowException(source.Length, position, size);
        return source.Slice(position, size);
    }

    internal int ReadDiscriminator(int prefix)
    {
        if (!TryGetFrameLength(prefix, out int length))
        {
            int declared = BinaryPrimitives.ReadInt32BigEndian(Slice(prefix, sizeof(int)));
            throw new MessageUnexpectedLengthException(typeof(Message), declared, source.Length - prefix);
        }

        var frame = new MessageReader(source[..length]);
        return BinaryPrimitives.ReadInt32BigEndian(frame.Slice(prefix + sizeof(int), sizeof(int)));
    }

    internal int CStringLength(int position)
    {
        var length = Slice(position, source.Length - position).IndexOf((byte)0);
        return length >= 0 ? length : throw new BufferOverflowException(source.Length, source.Length, 1);
    }

    internal bool TryGetFrameLength(int prefix, out int frameLength)
    {
        frameLength = 0;
        if (source.Length < prefix + sizeof(int))
            return false;
        var total = GetFrameLength(prefix);
        if (total > source.Length)
            return false;
        frameLength = total;
        return true;
    }

    internal int GetFrameLength(int prefix)
    {
        int length = BinaryPrimitives.ReadInt32BigEndian(source[prefix..]);
        if (length < sizeof(int) || length > int.MaxValue - prefix)
            throw new MessageUnexpectedLengthException(typeof(Message), length, source.Length - prefix);
        return length + prefix;
    }
}

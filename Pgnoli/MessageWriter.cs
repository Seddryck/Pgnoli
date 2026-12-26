using System.Buffers;
using System.Buffers.Binary;

namespace Pgnoli;

/// <summary>Appends to growable frame storage or to a caller-supplied fixed buffer.</summary>
internal sealed class MessageWriter : IBufferWriter<byte>
{
    private byte[] bytes;
    private readonly bool growable;
    internal int Position { get; set; }
    internal byte[] Storage => bytes;

    internal MessageWriter()
    {
        bytes = new byte[128];
        growable = true;
    }

    internal MessageWriter(byte[] destination, int position)
        => (bytes, Position) = (destination, position);

    private void Ensure(int size)
    {
        if (size < 0)
            throw new ArgumentOutOfRangeException(nameof(size));
        if (size <= bytes.Length - Position)
            return;
        if (!growable)
            throw new BufferOverflowException(bytes.Length, Position, size);
        Array.Resize(ref bytes, Math.Max(checked(Position + size), bytes.Length * 2));
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Ensure(sizeHint == 0 ? 1 : sizeHint);
        return bytes.AsSpan(Position);
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Ensure(sizeHint == 0 ? 1 : sizeHint);
        return bytes.AsMemory(Position);
    }

    public void Advance(int count)
    {
        if ((uint)count > bytes.Length - Position)
            throw new ArgumentOutOfRangeException(nameof(count));
        Position += count;
    }

    internal Span<byte> Reserve(int count)
    {
        if (count == 0)
            return Span<byte>.Empty;
        var span = GetSpan(count)[..count];
        Advance(count);
        return span;
    }

    internal byte[] FinishFrame(int lengthOffset)
    {
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(lengthOffset), Position - lengthOffset);
        return bytes[..Position];
    }
}

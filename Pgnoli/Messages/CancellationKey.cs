using System.Buffers.Binary;

namespace Pgnoli.Messages;

/// <summary>Opaque, immutable cancellation bytes. Preserve legacy four-byte value semantics.</summary>
internal readonly struct CancellationKey : IEquatable<CancellationKey>
{
    private readonly byte[]? bytes;
    internal int Length => bytes?.Length ?? 4;
    internal ReadOnlySpan<byte> Bytes => bytes ?? new byte[4];
    internal int LegacyValue => Length == 4 ? BinaryPrimitives.ReadInt32BigEndian(Bytes)
        : throw new InvalidOperationException("Use GetSecretKeyBytes() for variable-length keys.");

    internal CancellationKey(int value)
    {
        bytes = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
    }

    internal CancellationKey(ReadOnlySpan<byte> value)
    {
        if (value.Length is < 4 or > 256)
            throw new ArgumentOutOfRangeException(nameof(value), "Expected 4 to 256 cancellation key bytes.");
        bytes = value.ToArray();
    }

    internal static CancellationKey Read(Buffer buffer)
    {
        int length = buffer.Length - buffer.Position;
        if (length > 256) throw new InvalidDataException("Cancellation key exceeds 256 bytes.");
        return new(buffer.ReadBytes(Math.Max(4, length)));
    }

    internal void Write(Buffer buffer) => buffer.WriteBytes(bytes ?? new byte[4]);

    public bool Equals(CancellationKey other) => Bytes.SequenceEqual(other.Bytes);
    public override bool Equals(object? other) => other is CancellationKey key && Equals(key);
    public override int GetHashCode() => Length;
}

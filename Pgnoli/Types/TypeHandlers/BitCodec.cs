using System.Buffers.Binary;

namespace Pgnoli.Types.TypeHandlers;

internal sealed class BitCodec<T> where T : PgBitString
{
    private readonly int modifier;
    private readonly Func<string, T> create;

    public BitCodec(int modifier, Func<string, T> create)
        => (this.modifier, this.create) = (modifier, create);

    private void Validate(int count)
    {
        if (count < 0 || (modifier >= 0 && (typeof(T) == typeof(PgBit) ? count != modifier : count > modifier)))
            throw new FormatException($"Invalid bit count {count} for {typeof(T).Name} with modifier {modifier}.");
    }

    public string Format(T value)
    {
        Validate(value.Bits.Length);
        return value.Bits;
    }

    public T Parse(string bits)
    {
        Validate(bits.Length);
        return create(bits);
    }

    public byte[] Encode(T value)
    {
        var bits = Format(value);
        var bytes = new byte[4 + ((bits.Length + 7) / 8)];
        BinaryPrimitives.WriteInt32BigEndian(bytes, bits.Length);
        for (int i = 0; i < bits.Length; i++)
            if (bits[i] == '1')
                bytes[4 + (i / 8)] |= (byte)(128 >> (i % 8));
        return bytes;
    }

    public T Decode(byte[] bytes)
    {
        if (bytes.Length < 4)
            throw new InvalidDataException("Missing bit count.");
        int count = BinaryPrimitives.ReadInt32BigEndian(bytes);
        Validate(count);
        if ((count + 7L) / 8 != bytes.Length - 4)
            throw new InvalidDataException("Bit count does not match payload length.");
        return create(string.Create(count, bytes, (chars, source) =>
        {
            for (int i = 0; i < chars.Length; i++)
                chars[i] = (source[4 + (i / 8)] & (128 >> (i % 8))) == 0 ? '0' : '1';
        }));
    }
}

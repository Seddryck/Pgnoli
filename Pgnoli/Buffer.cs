using System.Buffers.Binary;
using System.Text;

namespace Pgnoli;

/// <summary>Compatibility adapter for message payloads and existing type handlers.</summary>
public class Buffer
{
    private byte[]? source;
    private int position;
    private MessageWriter? writer;
    private MessageWriter Writer => writer ??= new MessageWriter(GetBytes(), position);
    private MessageReader Reader => new(GetBytes());
    protected Encoding StringEncoding { get; } = Encoding.UTF8;

    public int Position
    {
        get => writer?.Position ?? position;
        internal set
        {
            if (writer != null)
                writer.Position = value;
            else
                position = value;
        }
    }

    public int Length => GetBytes().Length;
    public Buffer(byte[] bytes) => source = bytes;
    public Buffer() { }
    internal Buffer(MessageWriter writer) => this.writer = writer;

    public void Allocate(int length)
    {
        if (source != null || writer != null)
            throw new BufferAlreadyAllocatedException();
        source = new byte[length];
    }

    public void TrimEnd(int length)
    {
        source = GetBytes()[..length];
        position = Math.Min(Position, length);
        writer = null;
    }

    public void Reset() => Position = 0;
    public void Forward(int value)
    {
        if (value < -Position || value > Length - Position)
            throw new BufferOverflowException(Length, Position, value);
        Position += value;
    }

    public bool IsEnd() => Position == Length;
    public byte[] GetBytes() => writer?.Storage ?? source ?? throw new BufferNotAllocatedException();
    public byte Peek() => Reader.Slice(Position, 1)[0];

    private ReadOnlySpan<byte> Take(int size)
    {
        var bytes = Reader.Slice(Position, size);
        Position += size;
        return bytes;
    }

    public short ReadShort() => BinaryPrimitives.ReadInt16BigEndian(Take(sizeof(short)));
    internal ushort ReadUInt16() => BinaryPrimitives.ReadUInt16BigEndian(Take(sizeof(ushort)));
    public int ReadInt() => BinaryPrimitives.ReadInt32BigEndian(Take(sizeof(int)));
    protected T ReadNumeric<T>()
    {
        if (typeof(T) == typeof(short)) return (T)(object)ReadShort();
        if (typeof(T) == typeof(int)) return (T)(object)ReadInt();
        if (typeof(T) == typeof(long)) return (T)(object)BinaryPrimitives.ReadInt64BigEndian(Take(sizeof(long)));
        throw new NotSupportedException(typeof(T).Name);
    }

    protected void WriteNumeric<T>(T value)
    {
        switch (value)
        {
            case short number: WriteShort(number); break;
            case int number: WriteInt(number); break;
            case long number: WriteLong(number); break;
            default: throw new NotSupportedException(typeof(T).Name);
        }
    }

    protected T ApplyEndianness<T>(T value)
    {
        if (!BitConverter.IsLittleEndian)
            return value;

        return value switch
        {
            short x => (T)Convert.ChangeType(BinaryPrimitives.ReverseEndianness(x), typeof(T)),
            int x => (T)Convert.ChangeType(BinaryPrimitives.ReverseEndianness(x), typeof(T)),
            long x => (T)Convert.ChangeType(BinaryPrimitives.ReverseEndianness(x), typeof(T)),
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };
    }

    public byte ReadByte() => Take(1)[0];

    public char ReadAsciiChar()
    {
        var c = (char)ReadByte();
        return char.IsAscii(c) ? c : throw new BufferUnexpectedCharException(c);
    }

    public string ReadStringUntilNullTerminator()
    {
        var length = Reader.CStringLength(Position);
        return StringEncoding.GetString(Take(length + 1)[..length]);
    }

    public string ReadFixedSizeString(int size) => StringEncoding.GetString(Take(size));
    public byte[] ReadBytes(int size) => Take(size).ToArray();

    public void WriteByte(byte value) => Writer.Reserve(1)[0] = value;

    public void WriteAsciiChar(char value)
    {
        if (!char.IsAscii(value))
            throw new BufferUnexpectedCharException(value);
        WriteByte((byte)value);
    }

    public void WriteAsciiStringNullTerminator(string value) => WriteAscii(value, true);
    public void WriteFixedSizeString(string value) => WriteAscii(value, false);

    private void WriteAscii(string value, bool terminate)
    {
        foreach (var c in value)
            if (!char.IsAscii(c))
                throw new BufferUnexpectedCharException(c);
        var target = Writer.Reserve(value.Length + (terminate ? 1 : 0));
        Encoding.ASCII.GetBytes(value, target);
        if (terminate)
            target[^1] = 0;
    }

    internal void WriteCString(string value)
    {
        WriteString(value);
        WriteByte(0);
    }

    public void WriteString(string value)
        => StringEncoding.GetBytes(value, Writer.Reserve(StringEncoding.GetByteCount(value)));

    public void WriteShort(short value) => BinaryPrimitives.WriteInt16BigEndian(Writer.Reserve(sizeof(short)), value);
    internal void WriteUInt16(ushort value) => BinaryPrimitives.WriteUInt16BigEndian(Writer.Reserve(sizeof(ushort)), value);
    public void WriteInt(int value) => BinaryPrimitives.WriteInt32BigEndian(Writer.Reserve(sizeof(int)), value);
    internal void WriteLong(long value) => BinaryPrimitives.WriteInt64BigEndian(Writer.Reserve(sizeof(long)), value);
    public void WriteBytes(byte[] bytes) => bytes.AsSpan().CopyTo(Writer.Reserve(bytes.Length));
}

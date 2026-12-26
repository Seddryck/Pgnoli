using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli
{
    public class Buffer
    {
        protected Encoding StringEncoding { get; } = Encoding.UTF8;
        private byte[]? Bytes { get; set; }
        public int Position { get; internal set; } = 0;

        public int Length => Bytes?.Length ?? throw new BufferNotAllocatedException();

        public Buffer(byte[] bytes)
            => Bytes = bytes;

        public Buffer()
        { }

        private bool growable;
        internal static Buffer CreateWriter() => new(new byte[128]) { growable = true };

        private void EnsureCapacity(int size)
        {
            if (Bytes is null)
                throw new BufferNotAllocatedException();
            if (size <= Length - Position)
                return;
            if (!growable)
                throw new BufferOverflowException(Length, Position, size);
            var bytes = Bytes;
            Array.Resize(ref bytes, Math.Max(checked(Position + size), Length * 2));
            Bytes = bytes;
        }

        public void Allocate(int length)
        {
            if (Bytes is not null)
                throw new BufferAlreadyAllocatedException();
            Bytes = new byte[length];
        }

        public void TrimEnd(int length)
        {
            if (Bytes is null)
                throw new BufferNotAllocatedException();
            Bytes = Bytes[0 .. length];
        }

        public void Reset()
            => Position = 0;

        public void Forward(int value)
            => Position += value;

        public bool IsEnd()
            => Position == Length;

        public byte[] GetBytes() => Bytes ?? throw new BufferNotAllocatedException();

        public byte Peek()
        {
            if (Bytes is null)
                throw new BufferNotAllocatedException();

            if (Position >= Length)
                throw new BufferOverflowException(Length, Position, 1);

            return Bytes[Position];
        }

        public short ReadShort()
            => ReadNumeric<short>();

        public int ReadInt()
            => ReadNumeric<int>();

        protected T ReadNumeric<T>()
        {
            if (Bytes is null)
                throw new BufferNotAllocatedException();

            var size = Unsafe.SizeOf<T>();
            if (size > Length - Position)
                throw new BufferOverflowException(Length, Position, size);

            var result = Unsafe.ReadUnaligned<T>(ref Bytes[Position]);
            result = ApplyEndianness(result);
            Position += size;
            return result;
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

        public byte ReadByte()
        {
            if (Bytes is null)
                throw new BufferNotAllocatedException();

            if (Position >= Length)
                throw new BufferOverflowException(Length, Position, 1);

            return Bytes[Position++];
        }

        public char ReadAsciiChar()
        {
            if (Bytes is null)
                throw new BufferNotAllocatedException();

            if (Position > Length)
                throw new BufferOverflowException(Length, Position, 1);

            var c = Convert.ToChar(ReadByte());

            if (!char.IsAscii(c))
                throw new BufferUnexpectedCharException(c);
            return c;
        }

        public string ReadStringUntilNullTerminator()
        {
            var start = Position;
            while (ReadByte() != 0) { }
            return StringEncoding.GetString(GetBytes(), start, Position - start - 1);
        }

        public string ReadFixedSizeString(int size)
        {
            var sb = new StringBuilder(size);

            for (int i = 0; i < size; i++)
            {
                var c = Convert.ToChar(ReadByte());
                sb.Append(c);
            }
            return sb.ToString();
        }

        public byte[] ReadBytes(int size)
        {
            if (Bytes is null)
                throw new BufferNotAllocatedException();

            if (size > Length - Position)
                throw new BufferOverflowException(Length, Position, size);

            var values = new byte[size];
            Bytes.AsSpan(Position..(Position + size)).CopyTo(values);
            Position += size;
            return values;
        }

        public void WriteByte(byte value)
        {
            EnsureCapacity(1);
            Bytes![Position++] = value;
        }

        public void WriteAsciiChar(char value)
        {
            if (!char.IsAscii(value))
                throw new BufferUnexpectedCharException(value);
            WriteByte((byte)value);
        }

        public void WriteAsciiStringNullTerminator(string value)
        {
            EnsureCapacity(value.Length + 1);
            WriteFixedSizeString(value);
            WriteByte(0);
        }

        public void WriteFixedSizeString(string value)
        {
            EnsureCapacity(value.Length);
            foreach (var c in value)
                WriteAsciiChar(c);
        }

        internal void WriteCString(string value)
        {
            WriteString(value);
            WriteByte(0);
        }

        public void WriteString(string value)
        {
            EnsureCapacity(StringEncoding.GetByteCount(value));
            Position += StringEncoding.GetBytes(value, Bytes.AsSpan(Position));
        }

        public void WriteShort(short value) => WriteNumeric(value);
        public void WriteInt(int value) => WriteNumeric(value);
        internal void WriteLong(long value) => WriteNumeric(value);

        protected void WriteNumeric<T>(T value)
        {
            var size = Unsafe.SizeOf<T>();
            EnsureCapacity(size);
            Unsafe.WriteUnaligned(ref Bytes![Position], ApplyEndianness(value));
            Position += size;
        }

        public void WriteBytes(byte[] bytes)
        {
            EnsureCapacity(bytes.Length);
            bytes.CopyTo(Bytes!, Position);
            Position += bytes.Length;
        }
    }
}

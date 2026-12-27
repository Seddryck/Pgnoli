using System.Text;

namespace Pgnoli.Messages;

/// <summary>A tagged or untagged PostgreSQL protocol frame.</summary>
public abstract class Message
{
    private byte[]? frame;
    private bool decoded;
    protected Encoding StringEncoding { get; } = Encoding.UTF8;

    /// <summary>Wire length including its four bytes, excluding the optional tag.</summary>
    public int Length { get; protected internal set; }

    protected Message(byte[] bytes) => frame = bytes.ToArray();
    internal Message(ReadOnlySpan<byte> bytes) => frame = bytes.ToArray();
    protected Message() { }

    /// <summary>Obtain a complete frame for transport.</summary>
    /// <returns>A new array. Changing it leaves the stored frame unchanged.</returns>
    public byte[] GetBytes()
    {
        if (frame == null)
            Write();
        return frame!.ToArray();
    }

    // Compatibility hook for existing subclasses. Framing uses actual bytes written.
    protected virtual int GetPayloadLength() => Length - 4;

    internal void Write()
    {
        frame = MessageSerializer.Encode(this);
        Length = frame.Length - PrefixLength;
        decoded = true;
    }

    /// <summary>Decode a byte-array constructor once. Repeating Read returns the same consumed count.</summary>
    public virtual int Read()
    {
        if (frame == null)
            Write();
        if (!decoded)
        {
            MessageSerializer.Decode(this, frame!);
            var count = Length + PrefixLength;
            if (frame!.Length != count)
                frame = frame[..count];
            decoded = true;
        }
        return Length + PrefixLength;
    }

    protected internal abstract void WritePayload(Buffer buffer);
    protected internal abstract void ReadPayload(Buffer buffer);
    protected internal virtual void ReadPrefix(Buffer buffer) { }
    protected internal virtual int PrefixLength => 0;
}

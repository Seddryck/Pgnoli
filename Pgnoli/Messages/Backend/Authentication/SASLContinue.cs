namespace Pgnoli.Messages.Backend.Authentication;

/// <summary>Request the next SASLResponse.</summary>
public sealed class SASLContinue : CodeMessage
{
    public const char Code = 'R';
    private byte[] data = Array.Empty<byte>();
    public byte[] Data => data.ToArray();

    internal SASLContinue(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private SASLContinue() : base(Code) { }

    public static SASLContinue Create(byte[] data)
        => MessageSerializer.Build(new SASLContinue() { data = data.ToArray() });

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(11);
        buffer.WriteBytes(data);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        if (buffer.ReadInt() != 11)
            throw new ArgumentException("Unexpected authentication subtype.", nameof(buffer));
        data = buffer.ReadBytes(buffer.Length - buffer.Position);
    }
}

namespace Pgnoli.Messages.Backend.Authentication;

/// <summary>Send final server data before Ok.</summary>
public sealed class SASLFinal : CodeMessage
{
    public const char Code = 'R';
    private byte[] data = Array.Empty<byte>();
    public byte[] Data => data.ToArray();

    internal SASLFinal(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private SASLFinal() : base(Code) { }

    public static SASLFinal Create(byte[] data)
        => MessageSerializer.Build(new SASLFinal() { data = data.ToArray() });

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(12);
        buffer.WriteBytes(data);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        if (buffer.ReadInt() != 12)
            throw new ArgumentException("Unexpected authentication subtype.", nameof(buffer));
        data = buffer.ReadBytes(buffer.Length - buffer.Position);
    }
}

namespace Pgnoli.Messages.Backend.Authentication;

/// <summary>Continue the GSS or SSPI exchange.</summary>
public sealed class GSSContinue : CodeMessage
{
    public const char Code = 'R';
    private byte[] data = Array.Empty<byte>();
    public byte[] Data => data.ToArray();

    internal GSSContinue(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private GSSContinue() : base(Code) { }

    public static GSSContinue Create(byte[] data)
        => MessageSerializer.Build(new GSSContinue() { data = data.ToArray() });

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(8);
        buffer.WriteBytes(data);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        if (buffer.ReadInt() != 8)
            throw new ArgumentException("Unexpected authentication subtype.", nameof(buffer));
        data = buffer.ReadBytes(buffer.Length - buffer.Position);
    }
}

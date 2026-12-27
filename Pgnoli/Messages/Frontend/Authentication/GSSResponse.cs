namespace Pgnoli.Messages.Frontend.Authentication;

/// <summary>Reply to GSS, GSSContinue or SSPI.</summary>
public sealed class GSSResponse : CodeMessage
{
    public const char Code = 'p';
    private byte[] data = Array.Empty<byte>();
    public byte[] Data => data.ToArray();

    internal GSSResponse(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private GSSResponse() : base(Code) { }

    public static GSSResponse Create(byte[] data)
        => MessageSerializer.Build(new GSSResponse() { data = data.ToArray() });

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteBytes(data);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        data = buffer.ReadBytes(buffer.Length - buffer.Position);
    }
}

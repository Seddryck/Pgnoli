namespace Pgnoli.Messages.Frontend.Authentication;

/// <summary>Reply to SASLContinue.</summary>
public sealed class SASLResponse : CodeMessage
{
    public const char Code = 'p';
    private byte[] data = Array.Empty<byte>();
    public byte[] Data => data.ToArray();

    internal SASLResponse(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private SASLResponse() : base(Code) { }

    public static SASLResponse Create(byte[] data)
        => MessageSerializer.Build(new SASLResponse() { data = data.ToArray() });

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteBytes(data);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        data = buffer.ReadBytes(buffer.Length - buffer.Position);
    }
}

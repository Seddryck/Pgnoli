namespace Pgnoli.Messages.Backend.Authentication;

/// <summary>Request SSPI authentication.</summary>
public sealed class SSPI : CodeMessage
{
    public const char Code = 'R';

    internal SSPI(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private SSPI() : base(Code) { }

    public static SSPI Create()
        => MessageSerializer.Build(new SSPI());

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(9);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        if (buffer.ReadInt() != 9)
            throw new ArgumentException("Unexpected authentication subtype.", nameof(buffer));
    }
}

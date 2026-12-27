namespace Pgnoli.Messages.Backend.Authentication;

/// <summary>Start a GSS exchange.</summary>
public sealed class GSS : CodeMessage
{
    public const char Code = 'R';

    internal GSS(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private GSS() : base(Code) { }

    public static GSS Create()
        => MessageSerializer.Build(new GSS());

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(7);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        if (buffer.ReadInt() != 7)
            throw new ArgumentException("Unexpected authentication subtype.", nameof(buffer));
    }
}

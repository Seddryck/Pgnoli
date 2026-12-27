namespace Pgnoli.Messages.Backend.Authentication;

/// <summary>Request Kerberos V5 during login.</summary>
public sealed class KerberosV5 : CodeMessage
{
    public const char Code = 'R';

    internal KerberosV5(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private KerberosV5() : base(Code) { }

    public static KerberosV5 Create()
        => MessageSerializer.Build(new KerberosV5());

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(2);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        if (buffer.ReadInt() != 2)
            throw new ArgumentException("Unexpected authentication subtype.", nameof(buffer));
    }
}

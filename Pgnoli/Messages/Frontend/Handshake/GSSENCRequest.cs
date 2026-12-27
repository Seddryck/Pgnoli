namespace Pgnoli.Messages.Frontend.Handshake;

/// <summary>Initial request for GSSAPI encryption.</summary>
public sealed class GSSENCRequest : Message
{
    internal const int RequestCode = 80877104;

    internal GSSENCRequest(ReadOnlySpan<byte> bytes) : base(bytes) { }

    private GSSENCRequest() { }

    protected internal override void WritePayload(Buffer buffer) => buffer.WriteInt(RequestCode);

    protected internal override void ReadPayload(Buffer buffer)
    {
        var code = buffer.ReadInt();
        if (code != RequestCode)
            throw new MessageUnexpectedCodeException(nameof(GSSENCRequest), code);
    }

    public static GSSENCRequest Create() => MessageSerializer.Build(new GSSENCRequest());

    public static GSSENCRequestBuilder Message => new();

    public sealed class GSSENCRequestBuilder : IMessageBuilder<GSSENCRequest>
    {
        internal GSSENCRequestBuilder() { }

        public GSSENCRequest Build() => Create();
    }
}

namespace Pgnoli.Messages.Frontend.Handshake;

/// <summary>Protocol 3.0 cancellation packet using the values from BackendKeyData.</summary>
public sealed class CancelRequest : Message
{
    internal const int RequestCode = 80877102;

    public readonly record struct CancelRequestPayload(int ProcessId, int SecretKey);
    public CancelRequestPayload Payload { get; private set; }

    internal CancelRequest(ReadOnlySpan<byte> bytes) : base(bytes) { }

    private CancelRequest(CancelRequestPayload payload) => Payload = payload;

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(RequestCode);
        buffer.WriteInt(Payload.ProcessId);
        buffer.WriteInt(Payload.SecretKey);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        var code = buffer.ReadInt();
        if (code != RequestCode)
            throw new MessageUnexpectedCodeException(nameof(CancelRequest), code);
        Payload = new CancelRequestPayload(buffer.ReadInt(), buffer.ReadInt());
    }

    public static CancelRequest Create(int processId, int secretKey)
        => MessageSerializer.Build(new CancelRequest(new CancelRequestPayload(processId, secretKey)));

    public static CancelRequestBuilder Message(int processId, int secretKey) => new(processId, secretKey);

    public sealed class CancelRequestBuilder : IMessageBuilder<CancelRequest>
    {
        private readonly CancelRequestPayload payload;

        internal CancelRequestBuilder(int processId, int secretKey)
            => payload = new CancelRequestPayload(processId, secretKey);

        public CancelRequest Build() => Create(payload.ProcessId, payload.SecretKey);
    }
}

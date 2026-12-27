namespace Pgnoli.Messages.Frontend.Handshake;

/// <summary>Cancellation packet using the values from BackendKeyData.</summary>
public sealed class CancelRequest : Message
{
    internal const int RequestCode = 80877102;

    public readonly record struct CancelRequestPayload(int ProcessId, int SecretKey)
    {
        internal CancellationKey Key { get; init; } = new(SecretKey);
        public int SecretKey
        {
            get => Key.LegacyValue;
            init => Key = new(value);
        }
        public byte[] GetSecretKeyBytes() => Key.Bytes.ToArray();
        public override string ToString() => $"ProcessId = {ProcessId}, SecretKey = [redacted]";
    }
    public CancelRequestPayload Payload { get; private set; }

    internal CancelRequest(ReadOnlySpan<byte> bytes) : base(bytes) { }

    private CancelRequest(CancelRequestPayload payload) => Payload = payload;

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(RequestCode);
        buffer.WriteInt(Payload.ProcessId);
        Payload.Key.Write(buffer);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        var code = buffer.ReadInt();
        if (code != RequestCode)
            throw new MessageUnexpectedCodeException(nameof(CancelRequest), code);
        Payload = new CancelRequestPayload(buffer.ReadInt(), 0) { Key = CancellationKey.Read(buffer) };
    }

    public static CancelRequest Create(int processId, ReadOnlySpan<byte> secretKey)
        => MessageSerializer.Build(new CancelRequest(new CancelRequestPayload(processId, 0) { Key = new(secretKey) }));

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

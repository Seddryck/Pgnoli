namespace Pgnoli.Messages.Frontend.Authentication;

public sealed class SASLInitialResponse : CodeMessage
{
    public const char Code = 'p';
    private byte[]? data;
    public string Mechanism { get; private set; } = "";
    /// <summary>Null means absent (-1). An empty array means present with zero bytes.</summary>
    public byte[]? Data => data?.ToArray();

    internal SASLInitialResponse(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private SASLInitialResponse() : base(Code) { }

    public static SASLInitialResponse Create(string mechanism, byte[]? data = null)
    {
        if (string.IsNullOrEmpty(mechanism) || mechanism.Contains('\0'))
            throw new ArgumentException("Expected a mechanism name.", nameof(mechanism));
        return MessageSerializer.Build(new SASLInitialResponse { Mechanism = mechanism, data = data?.ToArray() });
    }

    public static Builder Message(string mechanism) => new(mechanism);

    public sealed class Builder : IMessageBuilder<SASLInitialResponse>
    {
        private readonly string mechanism;
        private byte[]? response;
        internal Builder(string mechanism) => this.mechanism = mechanism;

        public Builder WithData(byte[]? value)
        {
            response = value?.ToArray();
            return this;
        }

        public SASLInitialResponse Build() => Create(mechanism, response);
    }

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteCString(Mechanism);
        buffer.WriteInt(data?.Length ?? -1);
        if (data != null)
            buffer.WriteBytes(data);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        Mechanism = buffer.ReadStringUntilNullTerminator();
        var length = buffer.ReadInt();
        if (Mechanism.Length == 0 || length < -1)
            throw new ArgumentException("Invalid SASL initial response.", nameof(buffer));
        data = length == -1 ? null : buffer.ReadBytes(length);
    }
}

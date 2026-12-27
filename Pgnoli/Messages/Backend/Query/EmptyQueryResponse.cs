namespace Pgnoli.Messages.Backend.Query;

public sealed class EmptyQueryResponse : CodeMessage
{
    public const char Code = 'I';

    internal EmptyQueryResponse(ReadOnlySpan<byte> bytes)
        : base(Code, bytes) { }

    private EmptyQueryResponse() : base(Code) { }

    protected internal override void WritePayload(Buffer buffer) { }
    protected internal override void ReadPayload(Buffer buffer) { }

    public static EmptyQueryResponse Create()
        => MessageSerializer.Build(new EmptyQueryResponse());

    public static EmptyQueryResponseBuilder Message => new();

    public sealed class EmptyQueryResponseBuilder : IMessageBuilder<EmptyQueryResponse>
    {
        internal EmptyQueryResponseBuilder() { }

        public EmptyQueryResponse Build() => Create();
    }
}

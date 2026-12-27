namespace Pgnoli.Messages.Backend.Query;

public sealed class NoData : CodeMessage
{
    public const char Code = 'n';

    internal NoData(ReadOnlySpan<byte> bytes)
        : base(Code, bytes) { }

    private NoData() : base(Code) { }

    protected internal override void WritePayload(Buffer buffer) { }
    protected internal override void ReadPayload(Buffer buffer) { }

    public static NoData Create()
        => MessageSerializer.Build(new NoData());

    public static NoDataBuilder Message => new();

    public sealed class NoDataBuilder : IMessageBuilder<NoData>
    {
        internal NoDataBuilder() { }

        public NoData Build() => Create();
    }
}

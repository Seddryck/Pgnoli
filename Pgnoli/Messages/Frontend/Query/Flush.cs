namespace Pgnoli.Messages.Frontend.Query;

public sealed class Flush : CodeMessage
{
    public const char Code = 'H';

    internal Flush(ReadOnlySpan<byte> bytes)
        : base(Code, bytes) { }

    private Flush() : base(Code) { }

    protected internal override void WritePayload(Buffer buffer) { }
    protected internal override void ReadPayload(Buffer buffer) { }

    public static Flush Create()
        => MessageSerializer.Build(new Flush());

    public static FlushBuilder Message => new();

    public sealed class FlushBuilder : IMessageBuilder<Flush>
    {
        internal FlushBuilder() { }

        public Flush Build() => Create();
    }
}

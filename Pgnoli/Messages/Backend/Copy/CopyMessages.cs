namespace Pgnoli.Messages.Backend.Copy;

public sealed class CopyData : CodeMessage
{
    public const char Code = 'd';
    private byte[] data = Array.Empty<byte>();
    public ReadOnlyMemory<byte> Data => data;

    internal CopyData(ReadOnlySpan<byte> frame) : base(Code, frame) { }
    private CopyData(ReadOnlyMemory<byte> payload) : base(Code) => data = payload.ToArray();

    protected internal override void WritePayload(Buffer buffer) => buffer.WriteBytes(data);
    protected internal override void ReadPayload(Buffer buffer) => data = buffer.ReadBytes(buffer.Length - buffer.Position);

    public static CopyData Create(ReadOnlyMemory<byte> payload) => MessageSerializer.Build(new CopyData(payload));
    public static CopyDataBuilder Message(ReadOnlyMemory<byte> payload) => new(payload);
    public sealed class CopyDataBuilder : IMessageBuilder<CopyData>
    {
        private readonly ReadOnlyMemory<byte> payload;
        internal CopyDataBuilder(ReadOnlyMemory<byte> payload) => this.payload = payload;
        public CopyData Build() => Create(payload);
    }
}

public sealed class CopyDone : CodeMessage
{
    public const char Code = 'c';
    internal CopyDone(ReadOnlySpan<byte> frame) : base(Code, frame) { }
    private CopyDone() : base(Code) { }

    protected internal override void WritePayload(Buffer buffer) { }
    protected internal override void ReadPayload(Buffer buffer) { }

    public static CopyDone Create() => MessageSerializer.Build(new CopyDone());
    public static CopyDoneBuilder Message => new();
    public sealed class CopyDoneBuilder : IMessageBuilder<CopyDone>
    {
        public CopyDone Build() => Create();
    }
}

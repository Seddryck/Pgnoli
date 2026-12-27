namespace Pgnoli.Messages.Frontend.Copy;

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

public sealed class CopyFail : CodeMessage
{
    public const char Code = 'f';
    public string Reason { get; private set; } = "";

    internal CopyFail(ReadOnlySpan<byte> frame) : base(Code, frame) { }
    private CopyFail(string reason) : base(Code)
    {
        ArgumentNullException.ThrowIfNull(reason);
        if (reason.Contains('\0'))
            throw new ArgumentException("COPY failure cannot contain NUL.", nameof(reason));
        Reason = reason;
    }

    protected internal override void WritePayload(Buffer buffer) => buffer.WriteCString(Reason);
    protected internal override void ReadPayload(Buffer buffer) => Reason = buffer.ReadStringUntilNullTerminator();

    public static CopyFail Create(string reason) => MessageSerializer.Build(new CopyFail(reason));
    public static CopyFailBuilder Message(string reason) => new(reason);
    public sealed class CopyFailBuilder : IMessageBuilder<CopyFail>
    {
        private readonly string reason;
        internal CopyFailBuilder(string reason) => this.reason = reason;
        public CopyFail Build() => Create(reason);
    }
}

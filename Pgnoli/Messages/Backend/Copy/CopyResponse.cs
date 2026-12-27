namespace Pgnoli.Messages.Backend.Copy;

public abstract class CopyResponse : CodeMessage
{
    public CopyFormat Format { get; private set; } = null!;

    private protected CopyResponse(char code, CopyFormat format) : base(code)
        => Format = format ?? throw new ArgumentNullException(nameof(format));
    private protected CopyResponse(char code, ReadOnlySpan<byte> frame) : base(code, frame) { }

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteByte((byte)Format.Overall);
        buffer.WriteShort((short)Format.Columns.Count);
        foreach (var column in Format.Columns)
            buffer.WriteShort((short)column);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        var overall = (EncodingFormat)buffer.ReadByte();
        var count = buffer.ReadShort();
        if (count < 0 || count * 2 != buffer.Length - buffer.Position)
            throw new InvalidDataException("Invalid COPY column count.");
        var columns = new EncodingFormat[count];
        for (var i = 0; i < count; i++)
            columns[i] = (EncodingFormat)buffer.ReadShort();
        Format = new CopyFormat(overall, columns);
    }
}

public sealed class CopyInResponse : CopyResponse
{
    public const char Code = 'G';
    internal CopyInResponse(ReadOnlySpan<byte> frame) : base(Code, frame) { }
    private CopyInResponse(CopyFormat format) : base(Code, format) { }

    public static CopyInResponse Create(CopyFormat format) => MessageSerializer.Build(new CopyInResponse(format));
    public static Builder Message(CopyFormat format) => new(format);
    public sealed class Builder : IMessageBuilder<CopyInResponse>
    {
        private readonly CopyFormat format;
        internal Builder(CopyFormat format) => this.format = format;
        public CopyInResponse Build() => Create(format);
    }
}

public sealed class CopyOutResponse : CopyResponse
{
    public const char Code = 'H';
    internal CopyOutResponse(ReadOnlySpan<byte> frame) : base(Code, frame) { }
    private CopyOutResponse(CopyFormat format) : base(Code, format) { }

    public static CopyOutResponse Create(CopyFormat format) => MessageSerializer.Build(new CopyOutResponse(format));
    public static Builder Message(CopyFormat format) => new(format);
    public sealed class Builder : IMessageBuilder<CopyOutResponse>
    {
        private readonly CopyFormat format;
        internal Builder(CopyFormat format) => this.format = format;
        public CopyOutResponse Build() => Create(format);
    }
}

public sealed class CopyBothResponse : CopyResponse
{
    public const char Code = 'W';
    internal CopyBothResponse(ReadOnlySpan<byte> frame) : base(Code, frame) { }
    private CopyBothResponse(CopyFormat format) : base(Code, format) { }

    public static CopyBothResponse Create(CopyFormat format) => MessageSerializer.Build(new CopyBothResponse(format));
    public static Builder Message(CopyFormat format) => new(format);
    public sealed class Builder : IMessageBuilder<CopyBothResponse>
    {
        private readonly CopyFormat format;
        internal Builder(CopyFormat format) => this.format = format;
        public CopyBothResponse Build() => Create(format);
    }
}

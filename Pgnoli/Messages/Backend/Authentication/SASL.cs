namespace Pgnoli.Messages.Backend.Authentication;

public sealed class SASL : CodeMessage
{
    public const char Code = 'R';
    public IReadOnlyList<string> Mechanisms { get; private set; } = Array.Empty<string>();

    internal SASL(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }
    private SASL() : base(Code) { }

    public static SASL Create(params string[] mechanisms)
    {
        ArgumentNullException.ThrowIfNull(mechanisms);
        if (mechanisms.Length == 0 || mechanisms.Any(m => string.IsNullOrEmpty(m) || m.Contains('\0')))
            throw new ArgumentException("Expected nonempty mechanism names.", nameof(mechanisms));
        return MessageSerializer.Build(new SASL { Mechanisms = Array.AsReadOnly(mechanisms.ToArray()) });
    }

    public static Builder Message => new();

    public sealed class Builder : IMessageBuilder<SASL>
    {
        private readonly List<string> names = new();
        public Builder WithMechanism(string name)
        {
            names.Add(name);
            return this;
        }

        public SASL Build() => Create(names.ToArray());
    }

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(10);
        foreach (var name in Mechanisms)
            buffer.WriteCString(name);
        buffer.WriteByte(0);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        if (buffer.ReadInt() != 10)
            throw new ArgumentException("Expected SASL.", nameof(buffer));
        var names = new List<string>();
        while (buffer.ReadStringUntilNullTerminator() is { Length: > 0 } name)
            names.Add(name);
        if (names.Count == 0)
            throw new ArgumentException("Missing SASL mechanism.", nameof(buffer));
        Mechanisms = names.AsReadOnly();
    }
}

namespace Pgnoli.Messages.Backend.Handshake;

/// <summary>Server protocol version and unrecognized startup option names in wire order.</summary>
public sealed class NegotiateProtocolVersion : CodeMessage
{
    public const char Code = 'v';

    public readonly record struct NegotiateProtocolVersionPayload(
        int SupportedVersion, IReadOnlyList<string> UnrecognizedOptions);

    public NegotiateProtocolVersionPayload Payload { get; private set; }

    internal NegotiateProtocolVersion(ReadOnlySpan<byte> bytes) : base(Code, bytes) { }

    private NegotiateProtocolVersion(int version, string[] options) : base(Code)
        => Payload = new NegotiateProtocolVersionPayload(version, Array.AsReadOnly(options));

    protected internal override void WritePayload(Buffer buffer)
    {
        buffer.WriteInt(Payload.SupportedVersion);
        buffer.WriteInt(Payload.UnrecognizedOptions.Count);
        foreach (var option in Payload.UnrecognizedOptions)
            buffer.WriteCString(option);
    }

    protected internal override void ReadPayload(Buffer buffer)
    {
        var version = buffer.ReadInt();
        var count = buffer.ReadInt();
        // Each name needs at least its terminator. Bound the allocation by the frame.
        if (count < 0 || count > buffer.Length - buffer.Position)
            throw new InvalidDataException("Invalid unrecognized protocol option count.");

        var options = new string[count];
        for (var i = 0; i < count; i++)
            options[i] = buffer.ReadStringUntilNullTerminator();
        Payload = new NegotiateProtocolVersionPayload(version, Array.AsReadOnly(options));
    }

    /// <param name="supportedVersion">The complete wire version, e.g. 0x00030000 for 3.0.</param>
    public static NegotiateProtocolVersionBuilder Message(int supportedVersion) => new(supportedVersion);

    public sealed class NegotiateProtocolVersionBuilder : IMessageBuilder<NegotiateProtocolVersion>
    {
        private readonly int version;
        private readonly List<string> options = new();

        internal NegotiateProtocolVersionBuilder(int supportedVersion) => version = supportedVersion;

        public NegotiateProtocolVersionBuilder WithOption(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            if (name.Contains('\0'))
                throw new ArgumentException("Protocol option names cannot contain NUL.", nameof(name));
            options.Add(name);
            return this;
        }

        public NegotiateProtocolVersion Build()
            => MessageSerializer.Build(new NegotiateProtocolVersion(version, options.ToArray()));
    }
}

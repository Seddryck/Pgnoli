namespace Pgnoli.Messages.Backend.Query;

public sealed class PortalSuspended : CodeMessage
{
    public const char Code = 's';

    internal PortalSuspended(ReadOnlySpan<byte> bytes)
        : base(Code, bytes) { }

    private PortalSuspended() : base(Code) { }

    protected internal override void WritePayload(Buffer buffer) { }
    protected internal override void ReadPayload(Buffer buffer) { }

    public static PortalSuspended Create()
        => MessageSerializer.Build(new PortalSuspended());

    public static PortalSuspendedBuilder Message => new();

    public sealed class PortalSuspendedBuilder : IMessageBuilder<PortalSuspended>
    {
        internal PortalSuspendedBuilder() { }

        public PortalSuspended Build() => Create();
    }
}

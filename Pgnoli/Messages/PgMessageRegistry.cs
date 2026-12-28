using System.Diagnostics.CodeAnalysis;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Frontend;

namespace Pgnoli.Messages;

public enum MessageDirection { Frontend, Backend }

/// <summary>Untagged requests have a null tag. Startup uses the baseline 3.0 version word.</summary>
public sealed record MessageRegistration(MessageDirection Direction, char? Tag, Type MessageType,
    int? Discriminator = null, AuthenticationResponse? Response = null, ProtocolPhase? Phase = null);

/// <summary>Configure before constructing the first parser. Frozen registries can be shared across connections.</summary>
public sealed partial class PgMessageRegistry
{
    private delegate T Decoder<out T>(ReadOnlySpan<byte> frame, BackendParser? backend) where T : Message;
    private sealed record Entry(MessageRegistration Metadata, Decoder<Message> Decode);
    private readonly Dictionary<(MessageDirection, char?), Entry[]> entries;
    private readonly object gate = new();
    private bool frozen;

    internal static PgMessageRegistry Default { get; } = new PgMessageRegistry(new());

    /// <summary>Only standard registrations, independent of all application extensions.</summary>
    public static IReadOnlyList<MessageRegistration> BuiltIns { get; } = Array.AsReadOnly(
        Default.entries.Values.SelectMany(group => group).Select(entry => entry.Metadata).ToArray());

    private PgMessageRegistry(Dictionary<(MessageDirection, char?), Entry[]> entries)
    {
        this.entries = entries;
        LoadBuiltIns();
        frozen = true;
    }

    // Groups are immutable. Adding a private subtype replaces only that registry's group.
    public PgMessageRegistry() => entries = new(Default.entries);

    internal PgMessageRegistry Freeze()
    {
        lock (gate) frozen = true;
        return this;
    }

    public void RegisterFrontend<T>(char tag, Func<byte[], T> decoder, ProtocolPhase? phase = null)
        where T : CodeMessage
        => Register(new(MessageDirection.Frontend, tag, typeof(T), Phase: phase), decoder);

    public void RegisterBackend<T>(char tag, Func<byte[], T> decoder) where T : CodeMessage
        => Register(new(MessageDirection.Backend, tag, typeof(T)), decoder);

    /// <summary>Match a big-endian Int32 at the start of the tagged payload.</summary>
    public void RegisterBackend<T>(char tag, int discriminator, Func<byte[], T> decoder) where T : CodeMessage
        => Register(new(MessageDirection.Backend, tag, typeof(T), discriminator), decoder);

    public void RegisterStartup<T>(int requestCode, Func<byte[], T> decoder) where T : Message
    {
        if (typeof(CodeMessage).IsAssignableFrom(typeof(T)) || requestCode >> 16 == 3)
            throw new ArgumentException("Expected an untagged request outside the 3.x protocol range.");
        Register(new(MessageDirection.Frontend, null, typeof(T), requestCode), decoder);
    }

    private void Register<T>(MessageRegistration key, Func<byte[], T> decoder) where T : Message
    {
        ArgumentNullException.ThrowIfNull(decoder);
        if (key.Tag is '\0' or > '\x7f')
            throw new ArgumentOutOfRangeException(nameof(key), "Use a nonzero ASCII tag.");
        if (key.Phase is { } phase && !Enum.IsDefined(phase))
            throw new ArgumentOutOfRangeException(nameof(key), "Unknown protocol phase.");

        lock (gate)
        {
            if (frozen) throw new InvalidOperationException("The registry is already in use.");
            Add(key, (frame, _) => DecodePrivate(key, decoder, frame));
        }
    }

    private static Message DecodePrivate<T>(MessageRegistration key, Func<byte[], T> decoder, ReadOnlySpan<byte> frame)
        where T : Message
    {
        var result = decoder(frame.ToArray());
        if (result == null || result.GetType() != key.MessageType ||
            (result as CodeMessage)?.MessageType != key.Tag ||
            !frame.SequenceEqual(result.GetBytes()))
            throw new InvalidDataException("The decoder must return the registered message for exactly the supplied frame.");
        return result;
    }

    private void Add(MessageRegistration key, Decoder<Message> decoder)
    {
        var address = (key.Direction, key.Tag);
        var group = entries.GetValueOrDefault(address) ?? Array.Empty<Entry>();
        if (group.Any(entry => Overlaps(entry.Metadata, key)))
            throw new ArgumentException($"Duplicate or ambiguous message registration for {key.Direction} {key.Tag}.");
        entries[address] = group.Append(new Entry(key, decoder)).ToArray();
    }

    // A catch-all cannot coexist with a narrower selector. Different selector kinds may overlap.
    private static bool Overlaps(MessageRegistration a, MessageRegistration b)
    {
        if (a.Discriminator.HasValue && b.Discriminator.HasValue) return a.Discriminator == b.Discriminator;
        if (a.Response.HasValue && b.Response.HasValue) return a.Response == b.Response;
        if (a.Phase.HasValue && b.Phase.HasValue) return a.Phase == b.Phase;
        return true;
    }

    internal bool TryParse(ReadOnlySpan<byte> input, FrontendDecodeContext context, BackendParser? backend,
        [NotNullWhen(true)] out Message? message, out int consumed)
    {
        message = null;
        consumed = 0;
        if (input.IsEmpty) return false;
        int prefix = backend == null && input[0] == 0 ? 0 : 1;
        Message result;
        int length;
        try
        {
            if (!new MessageReader(input).TryGetFrameLength(prefix, out length)) return false;
            result = Decode(input[..length], context, backend);
        }
        catch
        {
            Telemetry.Error("parse");
            throw;
        }

        // A private Read override must never decide where the next frame starts.
        if (result.Read() != length || result.Length != length - prefix)
            throw new InvalidDataException("The decoder returned an inconsistent frame length.");
        consumed = length;
        message = result;
        return true;
    }

    private Message Decode(ReadOnlySpan<byte> frame, FrontendDecodeContext context, BackendParser? backend)
    {
        var direction = backend == null ? MessageDirection.Frontend : MessageDirection.Backend;
        char? tag = backend == null && frame[0] == 0 ? null : (char)frame[0];
        if (!entries.TryGetValue((direction, tag), out var group))
            throw new MessageUnexpectedCodeException((char)frame[0], frame.ToArray());

        if (group[0].Metadata.Discriminator.HasValue)
        {
            int code = new MessageReader(frame).ReadDiscriminator(tag.HasValue ? 1 : 0);
            return SelectSubtype(group, tag, code).Decode(frame, backend);
        }
        return SelectContext(group, context, frame).Decode(frame, backend);
    }

    private static Entry SelectContext(Entry[] group, FrontendDecodeContext context, ReadOnlySpan<byte> frame)
    {
        foreach (var entry in group)
        {
            var key = entry.Metadata;
            if (key.Response.HasValue && key.Response != context.ExpectedResponse) continue;
            if (key.Phase.HasValue && key.Phase != context.Phase) continue;
            return entry;
        }
        if (group[0].Metadata.Response.HasValue) throw new InvalidOperationException("Unknown authentication response.");
        throw new MessageUnexpectedCodeException((char)frame[0], frame.ToArray());
    }

    private static Entry SelectSubtype(Entry[] group, char? tag, int code)
    {
        foreach (var entry in group)
            if (entry.Metadata.Discriminator == code) return entry;
        // Exact private startup codes precede the parser's general version-word fallback.
        if (tag == null && code >> 16 is > 0 and < 1234)
            return group.First(entry => entry.Metadata.MessageType == typeof(Frontend.Handshake.Startup));
        var kind = tag switch { null => "startup request or protocol version", 'R' => "authentication", _ => "subtype" };
        throw new MessageUnexpectedCodeException(kind, code);
    }
}

using System.Buffers;
using System.IO.Pipelines;
using NUnit.Framework;
using Pgnoli.Handlers;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Authentication;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Server;
using Buffer = Pgnoli.Buffer;

namespace Pgnoli.ConsumerTests;

public class MessageRegistryTest
{
    private const string Wire = "7E000000080000002A";

    private sealed class Tagged : CodeMessage
    {
        public Tagged(byte[] frame) : base((char)frame[0], frame) { }
        public int Value { get; private set; }
        protected override void ReadPayload(Buffer buffer) => Value = buffer.ReadInt();
        protected override void WritePayload(Buffer buffer) => buffer.WriteInt(Value);
    }

    private sealed class WrongLength : CodeMessage
    {
        public WrongLength(byte[] frame) : base('~', frame) { }
        public override int Read() => base.Read() + 1;
        protected override void ReadPayload(Buffer buffer) => buffer.ReadInt();
        protected override void WritePayload(Buffer buffer) => buffer.WriteInt(42);
    }

    private sealed class PrivateStartup : Message
    {
        public PrivateStartup(byte[] frame) : base(frame) { }
        public int Request { get; private set; }
        protected override void ReadPayload(Buffer buffer) => Request = buffer.ReadInt();
        protected override void WritePayload(Buffer buffer) => buffer.WriteInt(Request);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> bytes, Segment? previous = null)
        {
            Memory = bytes;
            if (previous == null) return;
            RunningIndex = previous.RunningIndex + previous.Memory.Length;
            previous.Next = this;
        }
    }

    [Test]
    public void SplitFrameIsOwnedAndBoundedBeforeCallingDecoder()
    {
        var registry = new PgMessageRegistry();
        int calls = 0;
        registry.RegisterFrontend('~', bytes =>
        {
            calls++;
            Assert.That(bytes, Is.EqualTo(Convert.FromHexString(Wire)));
            return Marker.Decode(bytes);
        });
        var parser = new FrontendParser(registry);
        var input = Convert.FromHexString(Wire + "5300000004");
        var first = new Segment(input.AsMemory(0, 3));
        var last = new Segment(input.AsMemory(3), first);
        var sequence = new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
        for (int i = 0; i < 9; i++)
        {
            Assert.That(parser.TryParse(sequence.Slice(0, i), out var partial, out var length), Is.False);
            Assert.That(partial, Is.Null);
            Assert.That(length, Is.Zero);
        }
        Assert.Throws<InvalidDataException>(() => parser.TryParse(sequence, out _, out _, 8));
        Assert.That(calls, Is.Zero);
        Assert.That(parser.TryParse(sequence, out var marker, out var used), Is.True);
        Assert.That(used, Is.EqualTo(9));
        Assert.That(parser.Parse(input, used, out _), Is.TypeOf<Sync>());
        Array.Clear(input);
        Assert.That(marker!.GetBytes(), Is.EqualTo(Convert.FromHexString(Wire)));
        Assert.That(((Marker)marker).Number, Is.EqualTo(42));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void StartupAndAuthenticationSubtypesCoexistWithBuiltIns()
    {
        var registry = new PgMessageRegistry();
        registry.RegisterStartup(12345678, bytes => new PrivateStartup(bytes));
        registry.RegisterBackend('R', 1001, bytes => new Tagged(bytes));
        registry.RegisterFrontend('~', Marker.Decode);
        registry.RegisterBackend('~', bytes => new Tagged(bytes));
        var frontend = new FrontendParser(registry);
        using var session = new SessionContext(Startup.Message("u", "d").Build());
        var backend = new BackendParser(session, registry);
        var startup = Convert.FromHexString("0000000800BC614E");
        var auth = Convert.FromHexString("5200000008000003E9");
        Assert.That(((PrivateStartup)frontend.Parse(startup, 0, out _)).Request, Is.EqualTo(12345678));
        Assert.That(frontend.Parse(Startup.Message("3.2", "u", "d").Build().GetBytes(), 0, out _), Is.TypeOf<Startup>());
        Assert.That(((Tagged)backend.Parse(auth)).Value, Is.EqualTo(1001));
        Assert.That(backend.Parse(Convert.FromHexString("520000000800000000")), Is.TypeOf<Ok>());
        Assert.Throws<MessageUnexpectedCodeException>(() => new BackendParser(session).Parse(auth));
        Assert.Throws<MessageUnexpectedCodeException>(() => backend.Parse(Convert.FromHexString("5200000008000003EA")));
        Assert.That(frontend.Parse(Convert.FromHexString(Wire), 0, out _), Is.TypeOf<Marker>());
        Assert.That(backend.Parse(Convert.FromHexString(Wire)), Is.TypeOf<Tagged>());
        Assert.That(PgMessageRegistry.BuiltIns.Any(m => m.Tag == '~' || m.Discriminator == 1001), Is.False);
    }

    [Test]
    public void RejectsCollisionsAndFreezesOnFirstUse()
    {
        var registry = new PgMessageRegistry();
        Assert.Throws<ArgumentException>(() => registry.RegisterFrontend('Q', Marker.Decode));
        Assert.Throws<ArgumentException>(() => registry.RegisterFrontend('p', Marker.Decode, ProtocolPhase.Ready));
        Assert.Throws<ArgumentException>(() => registry.RegisterStartup(80877102, bytes => new PrivateStartup(bytes)));
        Assert.Throws<ArgumentException>(() => registry.RegisterStartup(0x30002, bytes => new PrivateStartup(bytes)));
        Assert.Throws<ArgumentException>(() => registry.RegisterBackend('R', Marker.Decode));
        Assert.Throws<ArgumentException>(() => registry.RegisterBackend('R', 0, Marker.Decode));
        registry.RegisterBackend('~', 1, Marker.Decode);
        Assert.Throws<ArgumentException>(() => registry.RegisterBackend('~', Marker.Decode));
        registry.RegisterFrontend('~', Marker.Decode, ProtocolPhase.Ready);
        Assert.Throws<ArgumentException>(() => registry.RegisterFrontend('~', Marker.Decode));
        Assert.Throws<ArgumentException>(() => registry.RegisterFrontend('~', Marker.Decode, ProtocolPhase.Ready));
        _ = new FrontendParser(registry);
        Assert.Throws<InvalidOperationException>(() => registry.RegisterFrontend('!', Marker.Decode));
    }

    [Test]
    public void RejectsInvalidDecoderResultsAndMalformedPayloads()
    {
        FrontendParser Parser(Func<byte[], Marker> decode)
        {
            var registry = new PgMessageRegistry();
            registry.RegisterFrontend('~', decode);
            return new FrontendParser(registry);
        }
        var input = Convert.FromHexString(Wire);
        var registry = new PgMessageRegistry();
        registry.RegisterFrontend('~', bytes => new WrongLength(bytes));
        var parser = new FrontendParser(registry);
        Assert.Throws<InvalidDataException>(() => parser.Parse(input, 0, out _));
        Assert.Throws<InvalidDataException>(() => Parser(_ => null!).Parse(input, 0, out _));
        Assert.Throws<InvalidDataException>(() => Parser(_ => Marker.Create(43)).Parse(input, 0, out _));
        Assert.Throws<MessageNotFullyConsumedException>(() => Parser(Marker.Decode).Parse(
            Convert.FromHexString("7E000000090000002A00"), 0, out _));
        Assert.Throws<Pgnoli.BufferOverflowException>(() => Parser(Marker.Decode).Parse(
            Convert.FromHexString("7E000000075555555300000004"), 0, out _));
    }

    [Test]
    public void ParallelRegistriesStayLocal()
    {
        var a = new PgMessageRegistry();
        var b = new PgMessageRegistry();
        a.RegisterFrontend('~', Marker.Decode);
        b.RegisterFrontend('~', bytes => new Tagged(bytes));
        Parallel.For(0, 100, i =>
        {
            var parser = new FrontendParser(i % 2 == 0 ? a : b);
            var decoded = parser.Parse(Convert.FromHexString(Wire), 0, out _);
            Assert.That(decoded, Is.TypeOf(i % 2 == 0 ? typeof(Marker) : typeof(Tagged)));
        });
        Assert.Throws<MessageUnexpectedCodeException>(() => new FrontendParser().Parse(Convert.FromHexString(Wire), 0, out _));
    }

    private sealed class Sink : IMessageOutput
    {
        public List<Message> Frames { get; } = new();
        public ValueTask WriteAsync(Message message, CancellationToken token)
        {
            Frames.Add(message);
            return default;
        }
        public ValueTask FlushAsync(CancellationToken token) => default;
    }

    private sealed class Login : AuthenticationHandler
    {
        public override ValueTask<AuthenticationResult> AuthenticateAsync(SessionContext session, Message request,
            CancellationToken token) => new(session.StartupParameters["user"] == "challenge"
                ? AuthenticationResult.Challenge(GSS.Create()) : AuthenticationResult.Accept());
    }

    [Test]
    public async Task SharedRegistryUsesEachCoreDispatchersPhaseAndChallenge()
    {
        var registry = new PgMessageRegistry();
        registry.RegisterFrontend('~', Marker.Decode, ProtocolPhase.Ready);
        registry.RegisterFrontend('~', bytes => new Tagged(bytes), ProtocolPhase.Authentication);
        using var ready = new MessageDispatcher(new Sink(), authentication: new Login());
        using var login = new MessageDispatcher(new Sink(), authentication: new Login());
        await ready.DispatchAsync(Startup.Message("ok", "d").Build());
        await login.DispatchAsync(Startup.Message("challenge", "d").Build());

        var parser = new FrontendParser(registry);
        var marker = Convert.FromHexString(Wire);
        Assert.Throws<MessageUnexpectedCodeException>(() => parser.Parse(marker, 0, out _));
        parser.Context = login.DecodeContext;
        Assert.That(parser.Parse(marker, 0, out _), Is.TypeOf<Tagged>());
        var reply = Convert.FromHexString("70000000067800");
        Assert.That(parser.Parse(reply, 0, out _), Is.TypeOf<GSSResponse>());
        parser.Context = ready.DecodeContext;
        Assert.That(parser.Parse(reply, 0, out _), Is.TypeOf<Password>());
        Assert.That(parser.Parse(marker, 0, out _), Is.TypeOf<Marker>());
    }

    [Test]
    public async Task ServerUpdatesContextButDoesNotAuthorizeAnExtension()
    {
        var registry = new PgMessageRegistry();
        registry.RegisterFrontend('~', Marker.Decode, ProtocolPhase.Ready);
        var pipe = new Pipe();
        var sink = new Sink();
        await pipe.Writer.WriteAsync(Startup.Message("ok", "d").Build().GetBytes().Concat(Convert.FromHexString(Wire)).ToArray());
        await pipe.Writer.CompleteAsync();
        await PgConnection.RunAsync(new FrontendMessageReader(pipe.Reader, registry),
            new MessageDispatcher(sink, authentication: new Login()));
        await pipe.Reader.CompleteAsync();
        Assert.That(sink.Frames.Last(), Is.TypeOf<ErrorResponse>());
        Assert.That(((ErrorResponse)sink.Frames.Last()).Payload.SqlState, Is.EqualTo("08P01"));
    }
}

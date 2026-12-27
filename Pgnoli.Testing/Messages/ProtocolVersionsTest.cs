using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;

namespace Pgnoli.Testing.Messages;

public class ProtocolVersionsTest
{
    [TestCase("2.0", -1, -1, -1)]
    [TestCase("3.0", 0, -1, 0)]
    [TestCase("3.1", 0, -1, 0)]
    [TestCase("3.2", 0, 2, 2)]
    [TestCase("3.9", 0, 2, 2)]
    [TestCase("4.0", -1, -1, -1)]
    public void NegotiationMatrix(string request, int legacy, int strict, int both)
    {
        foreach (var (policy, expected) in new[] { (ProtocolVersions.V3_0, legacy),
            (ProtocolVersions.V3_2, strict), (ProtocolVersions.Both, both) })
        {
            using var machine = new ProtocolStateMachine(policy);
            var startup = Startup.Message(request, "u", "d").Build();
            var step = machine.Receive(startup);
            if (expected < 0)
            {
                Assert.That(step.Action, Is.EqualTo(ProtocolAction.Terminate));
                Assert.That(step.Frames.Single(), Is.TypeOf<ErrorResponse>());
                Assert.That(machine.Session, Is.Null);
                continue;
            }
            Assert.That(step.Action, Is.EqualTo(ProtocolAction.Authenticate));
            Assert.That(machine.Session!.ProtocolVersion, Is.EqualTo(new Version(3, expected)));
            if (expected == startup.Payload.Minor)
                Assert.That(step.Frames, Is.Empty);
            else
                Assert.That(step.Frames.Single().GetBytes(), Is.EqualTo(Convert.FromHexString(
                    expected == 2 ? "760000000C0003000200000000" : "760000000C0003000000000000")));
        }
    }

    [Test]
    public void UnsupportedOptionsAreReportedEvenWithoutDowngrade()
    {
        using var machine = new ProtocolStateMachine(ProtocolVersions.Both);
        var step = machine.Receive(Startup.Message("3.2", "u", "d")
            .WithOption("_pq_.one", "a").WithOption("application_name", "fixture")
            .WithOption("_pq_.two", "b").Build());
        var reply = (NegotiateProtocolVersion)step.Frames.Single();
        Assert.That(reply.Payload.SupportedVersion, Is.EqualTo(0x00030002));
        Assert.That(reply.Payload.UnrecognizedOptions, Is.EqualTo(new[] { "_pq_.one", "_pq_.two" }));
        Assert.That(machine.Session!.StartupParameters["application_name"], Is.EqualTo("fixture"));
    }

    [Test]
    public void RejectsInvalidConfigurationAndWrongLegacyKey()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProtocolStateMachine((ProtocolVersions)42));
        using var machine = new ProtocolStateMachine();
        machine.Receive(Startup.Message("u", "d").Build());
        Assert.Throws<ArgumentException>(() => machine.AcceptAuthentication(BackendKeyData.Create(1, new byte[32])));
    }

    [TestCase(true, "4B0000000D000000010102030405")]
    [TestCase(false, "0000001104D2162E000000010102030405")]
    public void VariableKeyFrame(bool backend, string hex)
    {
        using var session = new SessionContext(Startup.Message("3.2", "u", "d").Build());
        var server = new BackendParser(session);
        var client = new FrontendParser();
        bool Read(ReadOnlySpan<byte> bytes, out Message? message, out int used)
            => backend ? server.TryParse(bytes, out message, out used) : client.TryParse(bytes, out message, out used);
        var expected = Convert.FromHexString(hex);
        var key = Convert.FromHexString("0102030405");
        Message created = backend ? BackendKeyData.Create(1, key) : CancelRequest.Create(1, key);
        key[0] = 0;
        Assert.That(created.GetBytes(), Is.EqualTo(expected));
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.That(Read(expected.AsSpan(0, i), out var partial, out var count), Is.False);
            Assert.That(partial, Is.Null);
            Assert.That(count, Is.Zero);
        }
        Assert.That(Read(Convert.FromHexString(hex + hex), out var parsed, out var used), Is.True);
        Assert.That(used, Is.EqualTo(expected.Length));
        Assert.That(parsed, Is.TypeOf(created.GetType()));
        Assert.That(parsed!.Read(), Is.EqualTo(used));
        Assert.That(MessageSerializer.Serialize(parsed), Is.EqualTo(expected));
        Assert.Throws<InvalidOperationException>(() => _ = backend
            ? ((BackendKeyData)parsed).Payload.SecretKey : ((CancelRequest)parsed).Payload.SecretKey);
    }

    [TestCase(4)]
    [TestCase(32)]
    [TestCase(256)]
    public void KeyBoundaries(int length)
    {
        var key = Enumerable.Range(0, length).Select(i => (byte)i).ToArray();
        var data = BackendKeyData.Create(1, key);
        Assert.That(data.GetBytes().Length, Is.EqualTo(9 + length));
        var cancel = CancelRequest.Create(1, data.Payload.GetSecretKeyBytes());
        Assert.That(cancel.GetBytes().Length, Is.EqualTo(12 + length));
        Assert.That(cancel.Payload.GetSecretKeyBytes(), Is.EqualTo(key));
        Assert.That(cancel.Payload.ToString(), Does.Contain("[redacted]"));
        Assert.That(data.Payload.ToString(), Does.Contain("[redacted]"));
    }

    [TestCase(3)]
    [TestCase(257)]
    public void InvalidLength(int length)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BackendKeyData.Create(1, new byte[length]));
        Assert.Throws<ArgumentOutOfRangeException>(() => CancelRequest.Create(1, new byte[length]));
        using var session = new SessionContext(Startup.Message("u", "d").Build());
        var backend = Convert.FromHexString(length == 3 ? "4B0000000B00000001" : "4B0000010900000001");
        var frontend = Convert.FromHexString(length == 3 ? "0000000F04D2162E00000001" : "0000010D04D2162E00000001");
        var error = length == 3 ? typeof(BufferOverflowException) : typeof(InvalidDataException);
        Assert.Throws(error, () => new BackendParser(session).Parse(backend.Concat(new byte[length]).ToArray()));
        Assert.Throws(error, () => new FrontendParser().Parse(frontend.Concat(new byte[length]).ToArray(), 0, out _));
    }
}

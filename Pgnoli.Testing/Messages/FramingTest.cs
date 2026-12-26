using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Messages;

public class FramingTest
{
    private sealed class LengthAwareMessage : CodeMessage
    {
        public byte[]? Payload { get; private set; }

        public LengthAwareMessage(byte[] bytes) : base('=', bytes) { }
        protected internal override void ReadPayload(Buffer buffer) => Payload = buffer.ReadBytes(Length - 4);
        protected internal override void WritePayload(Buffer buffer) => buffer.WriteBytes(Payload!);
    }

    [Test]
    public void SubclassCanUseValidatedLengthWhileDecoding()
    {
        var message = new LengthAwareMessage(Convert.FromHexString("3D000000052A5300000004"));
        Assert.That(message.Read(), Is.EqualTo(6));
        Assert.That(message.Length, Is.EqualTo(5));
        Assert.That(message.Payload, Is.EqualTo(new byte[] { 42 }));
    }

    [Test]
    public void QueryUsesUtf8ByteLength()
    {
        var query = Query.Message("SELECT 'é'").Build();
        var bytes = Convert.FromHexString("510000001053454C4543542027C3A92700");
        CheckFrame(query, bytes, 16);
        var decoded = (Query)new FrontendParser().Parse(bytes, 0, out _);
        Assert.That(decoded.Payload.Sql, Is.EqualTo(query.Payload.Sql));
        CheckFrame(decoded, bytes, 16);
    }

    [Test]
    public void StartupHasNoTag()
    {
        var bytes = Convert.FromHexString("0000001B0003000075736572007500646174616261736500640000");
        CheckFrame(Startup.Message("u", "d").Build(), bytes, 27);
        CheckFrame(new FrontendParser().Parse(bytes, 0, out _), bytes, 27);
    }

    [Test]
    public void DataRowDecodesOncePerInstance()
    {
        var bytes = Convert.FromHexString("440000000E0001000000040000002A");
        var fields = new[] { FieldDescription.Int("n", EncodingFormat.Binary) };
        var factory = new TypeHandlerFactory(new IsoYMD());
        var first = new DataRow(bytes, fields, factory);
        var second = new DataRow(bytes, fields, factory);
        CheckFrame(first, bytes, 14);
        CheckFrame(second, bytes, 14);
        Assert.That(first.Payload.Values, Has.Count.EqualTo(1));
        Assert.That(first.Payload.Values, Is.Not.SameAs(second.Payload.Values));
    }

    private static void CheckFrame(Message message, byte[] bytes, int length)
    {
        Assert.That(message.Read(), Is.EqualTo(bytes.Length));
        Assert.That(message.Read(), Is.EqualTo(bytes.Length));
        Assert.That(message.Length, Is.EqualTo(length));
        Assert.That(MessageSerializer.Serialize(message), Is.EqualTo(bytes));
        Assert.That(MessageSerializer.Serialize(message), Is.EqualTo(bytes));
        Assert.That(message.GetBytes(), Is.EqualTo(bytes));
    }
}

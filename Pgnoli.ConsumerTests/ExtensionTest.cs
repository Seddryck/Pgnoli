using NUnit.Framework;
// sample:extension-imports
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.PgTypes;
using Pgnoli.Types.TypeHandlers;
using Buffer = Pgnoli.Buffer;
// end-sample

namespace Pgnoli.ConsumerTests;

public class ExtensionTest
{
    [Test]
    public void HostChoosesTheExtension()
    {
        // sample:send-marker
        var sent = Marker.Create(42).GetBytes();
        var input = Convert.FromHexString("7E000000080000002A");
        var registry = new PgMessageRegistry();
        registry.RegisterFrontend<Marker>('~', Marker.Decode);
        var parser = new FrontendParser(registry);
        var received = (Marker)parser.Parse(input, 0, out var consumed);
        Console.WriteLine($"{Convert.ToHexString(sent)} = {received.Number}");
        // end-sample

        Assert.That(consumed, Is.EqualTo(9));
        Assert.That(sent, Is.EqualTo(input));
        Assert.That(received.Number, Is.EqualTo(42));
        Assert.That(received.Read(), Is.EqualTo(9));
        Assert.That(MessageSerializer.Serialize(received), Is.EqualTo(input));
        Assert.That(Marker.Create(43).GetBytes()[8], Is.EqualTo(43));
        Assert.Throws<MessageMismatchCodeException>(() => Marker.Decode(Convert.FromHexString("51000000080000002A")));
        Assert.Throws<MessageUnexpectedLengthException>(() => Marker.Decode(input[..^1]));
        Assert.Throws<MessageUnexpectedCodeException>(() => new Messages.Frontend.FrontendParser().Parse(input, 0, out _));
    }

    [Test]
    public void ReuseCustomBinaryFields()
    {
        // sample:register-code
        var registry = new PgTypeRegistry();
        registry.Register<ProductCode>(new PgType(51001, 4, -1), null, () => new ProductCodeHandler());
        var handlers = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO"), registry);
        var schema = RowDescription.Using(registry).With<ProductCode>("sku", EncodingFormat.Binary).Build();
        var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
        var wire = rows.Build(new ProductCode(42)).GetBytes();
        var decoded = rows.Read(Convert.FromHexString("440000000E0001000000040000002A"));
        Console.WriteLine($"{Convert.ToHexString(wire)} = {decoded.Payload.Values[0]}");
        // end-sample

        Assert.That(wire, Is.EqualTo(Convert.FromHexString("440000000E0001000000040000002A")));
        Assert.That(decoded.Payload.Values.Single(), Is.EqualTo(new ProductCode(42)));
        var missing = Convert.FromHexString("440000000A0001FFFFFFFF");
        Assert.That(rows.Build((object?)null).GetBytes(), Is.EqualTo(missing));
        Assert.That(rows.Read(missing).Payload.Values.Single(), Is.Null);
        Assert.That(rows.Build(new ProductCode(43)).GetBytes()[^1], Is.EqualTo(43));
        var field = schema.Payload.Fields.Single();
        field.FormatCode = EncodingFormat.Text;
        Assert.Throws<NotSupportedException>(() => handlers.Instantiate(field));
    }
}

// sample:marker
public sealed class Marker : CodeMessage
{
    public const char Code = '~';
    public int Number { get; private set; }

    private Marker(int value) : base(Code) => Number = value;
    private Marker(byte[] input) : base(Code, input) { }

    public static Marker Create(int value) => new(value);
    public static Marker Decode(byte[] frame)
    {
        var message = new Marker(frame);
        if (message.Read() != frame.Length) throw new InvalidDataException();
        return message;
    }

    protected override void WritePayload(Buffer buffer) => buffer.WriteInt(Number);
    protected override void ReadPayload(Buffer buffer) => Number = buffer.ReadInt();
}
// end-sample

// sample:product-code
public readonly record struct ProductCode(int Value);

public sealed class ProductCodeHandler : ITypeHandler
{
    public void Write(object value, ref Buffer buffer)
    {
        buffer.WriteInt(4);
        buffer.WriteInt(((ProductCode)value).Value);
    }

    public object Read(ref Buffer buffer)
    {
        if (buffer.ReadInt() != 4) throw new InvalidDataException();
        return new ProductCode(buffer.ReadInt());
    }
}
// end-sample

using Pgnoli.Messages;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types.TypeHandlers.Binary;

public class CustomTypeHandlerTest
{
    private enum State { Ready, Unknown }
    private readonly PgTypeRegistry registry = new();

    public CustomTypeHandlerTest()
    {
        registry.RegisterEnum(50001, new Dictionary<State, string> { [State.Ready] = "é" });
        registry.RegisterDomain(50002, 50001);
        registry.RegisterComposite(50003, 50002, 25, 25);
        registry.RegisterComposite(50004, 50003);
    }

    private ITypeHandler Handler(int oid, EncodingFormat format)
        => registry.Resolve(registry.GetTypeByOid(oid), format, new IsoYMD());

    [TestCase(EncodingFormat.Text, "000000072861622C636429")]
    [TestCase(EncodingFormat.Binary, "0000001800000002000004120000000261620000C355000000026364")]
    public void UnknownCharacterWidthsUseStrings(EncodingFormat format, string hex)
    {
        var local = new PgTypeRegistry();
        var domain = local.RegisterDomain(50005, 1042);
        var pair = local.RegisterComposite(50006, 1042, 50005);
        Assert.That(domain.BaseType.TypeModifier, Is.EqualTo(-1));
        Assert.That(pair.Fields[0].TypeModifier, Is.EqualTo(-1));
        var handler = local.Resolve(pair, format, new IsoYMD());
        var output = new Buffer(new MessageWriter());
        handler.Write(new PgComposite(50006, "ab", "cd"), ref output);
        var expected = Convert.FromHexString(hex);
        Assert.That(output.GetBytes()[..output.Position], Is.EqualTo(expected));
        var input = new Buffer(expected);
        Assert.That(((PgComposite)handler.Read(ref input)).Values, Is.EqualTo(new[] { "ab", "cd" }));
        Assert.That(local.GetDefault(typeof(char)).TypeModifier, Is.EqualTo(5));
    }

    [TestCase(EncodingFormat.Binary)]
    [TestCase(EncodingFormat.Text)]
    public void DomainUsesExactEnumLabel(EncodingFormat format)
    {
        var handler = Handler(50002, format);
        var field = new Buffer(new MessageWriter());
        handler.Write(State.Ready, ref field);
        Assert.That(field.GetBytes()[..field.Position], Is.EqualTo(Convert.FromHexString("00000002C3A9")));
        var input = new Buffer(Convert.FromHexString("00000002C3A90000000158"));
        Assert.That(handler.Read(ref input), Is.EqualTo(State.Ready));
        Assert.Throws<FormatException>(() => handler.Read(ref input));
        Assert.Throws<InvalidCastException>(() => handler.Write(State.Unknown, ref field));
    }

    [TestCase(EncodingFormat.Binary, "0000002A000000010000C3530000001E000000030000C35200000002C3A900000019FFFFFFFF0000001900000000")]
    [TestCase(EncodingFormat.Text, "0000000E282228C3A92C2C22222222292229")]
    public void NestedComposite(EncodingFormat format, string hex)
    {
        var handler = Handler(50004, format);
        var expected = Convert.FromHexString(hex);
        var output = new Buffer(new MessageWriter());
        handler.Write(new PgComposite(50004, new PgComposite(50003, State.Ready, null, "")), ref output);
        Assert.That(output.GetBytes()[..output.Position], Is.EqualTo(expected));
        var input = new Buffer(expected.Append((byte)42).ToArray());
        var outer = (PgComposite)handler.Read(ref input);
        Assert.That(((PgComposite)outer.Values.Single()!).Values, Is.EqualTo(new object?[] { State.Ready, null, "" }));
        Assert.That(input.ReadByte(), Is.EqualTo(42));
    }

    [Test]
    public void CompositeEscapes()
    {
        var handler = Handler(50003, EncodingFormat.Text);
        const string text = "(é,\"a,\"\"(b)\\\\\",\" \")";
        var output = new Buffer(new MessageWriter());
        handler.Write(new PgComposite(50003, State.Ready, "a,\"(b)\\", " "), ref output);
        Assert.That(System.Text.Encoding.UTF8.GetString(output.GetBytes(), 4, output.Position - 4), Is.EqualTo(text));
        var input = new Buffer(new byte[4 + System.Text.Encoding.UTF8.GetByteCount(text)]);
        input.WriteInt(input.Length - 4);
        input.WriteString(text);
        input.Reset();
        Assert.That(((PgComposite)handler.Read(ref input)).Values[1], Is.EqualTo("a,\"(b)\\"));
    }

    [TestCase("00000000")]
    [TestCase("000000010000C352FFFFFFFF")]
    [TestCase("000000010000C353FFFFFFFE")]
    [TestCase("000000010000C35300000004FF")]
    [TestCase("000000010000C353FFFFFFFF00")]
    public void InvalidComposite(string hex)
    {
        var field = new Buffer(Convert.FromHexString($"{hex.Length / 2:X8}" + hex));
        Assert.Throws<InvalidDataException>(() => Handler(50004, EncodingFormat.Binary).Read(ref field));
    }
}

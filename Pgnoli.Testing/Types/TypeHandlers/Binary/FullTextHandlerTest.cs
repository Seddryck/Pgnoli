using System.Text;
using Pgnoli.Messages;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;
using static Pgnoli.Types.PgTsQuery;

namespace Pgnoli.Testing.Types.TypeHandlers.Binary;

public class FullTextHandlerTest
{
    private static ITypeHandler Handler(int oid, EncodingFormat format)
    {
        var registry = new PgTypeRegistry();
        return registry.Resolve(registry.GetTypeByOid(oid), format, new IsoYMD());
    }

    private static Buffer Field(byte[] payload)
        => new(Convert.FromHexString($"{payload.Length:X8}").Concat(payload).Append((byte)42).ToArray());

    private static object Check(int oid, object value, EncodingFormat format, string text, string hex)
    {
        var handler = Handler(oid, format);
        var input = Field(format == EncodingFormat.Text ? Encoding.UTF8.GetBytes(text) : Convert.FromHexString(hex));
        var output = new Buffer(new MessageWriter());
        handler.Write(value, ref output);
        Assert.That(output.GetBytes()[..output.Position], Is.EqualTo(input.GetBytes()[..^1]));
        var decoded = handler.Read(ref input);
        Assert.That(input.ReadByte(), Is.EqualTo(42));
        return decoded;
    }

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void Vector(EncodingFormat format)
    {
        var vector = new PgTsVector(new PgTsLexeme("a'b\\", new(1, 'A'), new(2, 'B'), new(3, 'C'), new(16383)),
            new PgTsLexeme("é"));
        var result = (PgTsVector)Check(3614, vector, format, "'a''b\\\\':1A,2B,3C,16383 'é'",
            "000000026127625C000004C001800240033FFFC3A9000000");
        Assert.That(result.Lexemes.Select(l => l.Text), Is.EqualTo(new[] { "a'b\\", "é" }));
        Assert.That(result.Lexemes[0].Positions, Is.EqualTo(vector.Lexemes[0].Positions));
        Assert.That(result.Lexemes[1].Positions, Is.Empty);
        Assert.That(((PgTsVector)Check(3614, new PgTsVector(), format, "", "00000000")).Lexemes, Is.Empty);
    }

    [TestCase(EncodingFormat.Text)]
    [TestCase(EncodingFormat.Binary)]
    public void Query(EncodingFormat format)
    {
        var query = new PgTsQuery(new Or(new And(new Term("a", PgTsWeights.A | PgTsWeights.C, true),
            new Phrase(new Not(new Term("b")), new Term("c"), 2)), new Term("d")));
        var result = Check(3615, query, format, "'a':*AC & !'b' <2> 'c' | 'd'",
            "0000000802030100006400020202040002010000630002010100006200010A016100");
        Assert.That(result, Is.EqualTo(query));
        var empty = new PgTsQuery(Root: null);
        Assert.That(Check(3615, empty, format, "", "00000000"), Is.EqualTo(empty));
    }

    [Test]
    public void RightNestedTextQueryPreservesMaximumTreeDepth()
    {
        Node root = new Term("x");
        for (int i = 1; i < 256; i++)
            root = new And(new Term("x"), root);
        var handler = Handler(3615, EncodingFormat.Text);
        var output = new Buffer(new MessageWriter());
        handler.Write(new PgTsQuery(root), ref output);
        var input = new Buffer(output.GetBytes()[..output.Position]);
        Assert.That(handler.Read(ref input), Is.EqualTo(new PgTsQuery(root)));
        var tooDeep = Field(Encoding.UTF8.GetBytes(string.Join(" & ", Enumerable.Repeat("x", 257))));
        Assert.Throws<FormatException>(() => handler.Read(ref tooDeep));
    }

    [TestCase(3614)]
    [TestCase(3615)]
    public void OversizeTextIsRejected(int oid)
    {
        var words = Enumerable.Range(0, 514).Select(i => i.ToString("D4") + new string('x', 2043));
        var input = Field(Encoding.UTF8.GetBytes(string.Join(oid == 3614 ? " " : " & ", words)));
        Assert.Throws<FormatException>(() => Handler(oid, EncodingFormat.Text).Read(ref input));
    }

    [Test]
    public void GroupedQuery()
    {
        var input = Field(Encoding.UTF8.GetBytes("!(x | 'y''z') <-> (a <0> b)"));
        var actual = Handler(3615, EncodingFormat.Text).Read(ref input);
        Assert.That(actual, Is.EqualTo(new PgTsQuery(new Phrase(new Not(new Or(new Term("x"), new Term("y'z"))),
            new Phrase(new Term("a"), new Term("b"), 0)))));
    }

    [TestCase(3614, "FFFFFFFF")]
    [TestCase(3614, "00000001610000010000")]
    [TestCase(3614, "00000001610000020001")]
    [TestCase(3614, "0000000161616161")]
    [TestCase(3614, "000000016100000200020001")]
    [TestCase(3614, "0000000000")]
    [TestCase(3615, "000000010202")]
    [TestCase(3615, "000000010205")]
    [TestCase(3615, "000000010300")]
    [TestCase(3615, "000000010110006100")]
    [TestCase(3615, "000000010100026100")]
    [TestCase(3615, "0000000101000061")]
    [TestCase(3615, "000000020100006100")]
    [TestCase(3615, "00000001010000610000")]
    [TestCase(3615, "000000030204400101000061000100006200")]
    public void InvalidBinary(int oid, string hex)
    {
        var input = Field(Convert.FromHexString(hex));
        Assert.Throws<InvalidDataException>(() => Handler(oid, EncodingFormat.Binary).Read(ref input));
        Assert.That(input.ReadByte(), Is.EqualTo(42));
    }

    [TestCase(3614, "'a':0")]
    [TestCase(3614, "'a':16384")]
    [TestCase(3614, "'a':1X")]
    [TestCase(3614, "'a':1,1")]
    [TestCase(3614, "'z' 'a'")]
    [TestCase(3614, "'abc")]
    [TestCase(3615, "'x':")]
    [TestCase(3615, "'x' &")]
    [TestCase(3615, "x <16385> y")]
    [TestCase(3615, "x y")]
    [TestCase(3615, "(x")]
    [TestCase(3615, "''")]
    public void InvalidText(int oid, string text)
    {
        var input = Field(Encoding.UTF8.GetBytes(text));
        Assert.Throws<FormatException>(() => Handler(oid, EncodingFormat.Text).Read(ref input));
    }
}

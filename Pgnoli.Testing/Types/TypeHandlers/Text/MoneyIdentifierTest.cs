using Pgnoli.Messages;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types.TypeHandlers.Text;

public class MoneyIdentifierTest
{
    [TestCase(long.MinValue, "-$92,233,720,368,547,758.08")]
    [TestCase(-1L, "-$0.01")]
    [TestCase(0L, "$0.00")]
    [TestCase(123456L, "$1,234.56")]
    [TestCase(long.MaxValue, "$92,233,720,368,547,758.07")]
    [SetCulture("fr-FR")]
    public void Money(long units, string text)
        => Check(790, new PgMoney(units), Field(text));

    [TestCase(0u, "0")]
    [TestCase(2147483648u, "2147483648")]
    [TestCase(uint.MaxValue, "4294967295")]
    public void Identifiers(uint value, string text)
    {
        foreach (int oid in new[] { 26, 24, 2202, 2203, 2204, 2205, 2206, 3734, 3769, 4089, 4096, 4191 })
            Check(oid, value, Field(text));
    }

    [TestCase(790, "1,23 EUR")]
    [TestCase(790, "$1.234")]
    [TestCase(790, "$1,23.45")]
    [TestCase(790, "$92,233,720,368,547,758.08", typeof(OverflowException))]
    [TestCase(26, "4294967296", typeof(OverflowException))]
    [TestCase(26, "-1")]
    [TestCase(26, "1\0")]
    [TestCase(26, "")]
    [TestCase(2205, "public.orders")]
    [TestCase(2202, "abs(integer)")]
    [TestCase(2203, "+")]
    public void RejectsInvalidText(int oid, string text, Type? error = null)
    {
        var registry = new PgTypeRegistry();
        var handler = registry.Resolve(registry.GetTypeByOid(oid), EncodingFormat.Text, new IsoYMD());
        var input = new Buffer(Field(text));
        Assert.Throws(error ?? typeof(FormatException), () => handler.Read(ref input));
    }

    private static byte[] Field(string text)
        => new byte[] { 0, 0, 0, (byte)text.Length }.Concat(System.Text.Encoding.ASCII.GetBytes(text)).ToArray();

    private static void Check(int oid, object value, byte[] field)
    {
        var registry = new PgTypeRegistry();
        var handler = registry.Resolve(registry.GetTypeByOid(oid), EncodingFormat.Text, new IsoYMD());
        var output = new Buffer(new byte[field.Length]);
        handler.Write(value, ref output);
        Assert.That(output.GetBytes(), Is.EqualTo(field));
        var input = new Buffer(field.Append((byte)42).ToArray());
        Assert.That(handler.Read(ref input), Is.EqualTo(value));
        Assert.That(input.Peek(), Is.EqualTo(42));
    }
}

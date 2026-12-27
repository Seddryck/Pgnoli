using Pgnoli.Messages;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Testing.Types.TypeHandlers.Binary;

public class MoneyIdentifierTest
{
    [TestCase(long.MinValue, "8000000000000000")]
    [TestCase(-12345L, "FFFFFFFFFFFFCFC7")]
    [TestCase(0L, "0000000000000000")]
    [TestCase(long.MaxValue, "7FFFFFFFFFFFFFFF")]
    public void Money(long units, string hex)
        => Check(790, new PgMoney(units), Convert.FromHexString("00000008" + hex));

    [TestCase(0u, "00000000")]
    [TestCase(2147483648u, "80000000")]
    [TestCase(uint.MaxValue, "FFFFFFFF")]
    public void Identifiers(uint value, string hex)
    {
        foreach (int oid in new[] { 26, 24, 2202, 2203, 2204, 2205, 2206, 3734, 3769, 4089, 4096, 4191 })
            Check(oid, value, Convert.FromHexString("00000004" + hex));
    }

    [TestCase(790, "0000000400000000")]
    [TestCase(790, "0000000800000000000000")]
    [TestCase(26, "00000003000000")]
    [TestCase(2205, "00000004000000")]
    [TestCase(26, "FFFFFFFF")]
    public void RejectsWrongLengthOrTruncation(int oid, string hex)
    {
        var registry = new PgTypeRegistry();
        var handler = registry.Resolve(registry.GetTypeByOid(oid), EncodingFormat.Binary, new IsoYMD());
        var input = new Buffer(Convert.FromHexString(hex));
        Assert.Throws<InvalidDataException>(() => handler.Read(ref input));
    }

    private static void Check(int oid, object value, byte[] field)
    {
        var registry = new PgTypeRegistry();
        var handler = registry.Resolve(registry.GetTypeByOid(oid), EncodingFormat.Binary, new IsoYMD());
        var output = new Buffer(new byte[field.Length]);
        handler.Write(value, ref output);
        Assert.That(output.GetBytes(), Is.EqualTo(field));
        var input = new Buffer(field.Append((byte)42).ToArray());
        Assert.That(handler.Read(ref input), Is.EqualTo(value));
        Assert.That(input.Peek(), Is.EqualTo(42));
    }
}

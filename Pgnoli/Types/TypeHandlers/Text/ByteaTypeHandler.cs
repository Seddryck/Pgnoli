using System.Text;

namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class ByteaTypeHandler : BaseTextTypeHandler<byte[]>
{
    protected override string Convert(byte[] value) => @"\x" + System.Convert.ToHexString(value).ToLowerInvariant();

    protected override byte[] Parse(string value)
        => value.StartsWith(@"\x", StringComparison.Ordinal)
            ? ParseHex(value.AsSpan(2)) : ParseEscapes(value);

    private static byte[] ParseHex(ReadOnlySpan<char> value)
    {
        var hex = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (c is ' ' or '\t' or '\r' or '\n' && hex.Length % 2 == 0)
                continue;
            hex.Append(c);
        }
        return System.Convert.FromHexString(hex.ToString());
    }

    private static byte[] ParseEscapes(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        int count = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != '\\')
                bytes[count++] = bytes[i];
            else if (++i < bytes.Length && bytes[i] == '\\')
                bytes[count++] = (byte)'\\';
            else
            {
                bytes[count++] = ParseOctal(bytes.AsSpan(i));
                i += 2;
            }
        }
        return bytes[..count];
    }

    private static byte ParseOctal(ReadOnlySpan<byte> digits)
    {
        if (digits.Length < 3)
            throw new FormatException("Incomplete bytea escape.");

        int high = digits[0] - '0';
        int middle = digits[1] - '0';
        int low = digits[2] - '0';
        if (high is < 0 or > 3 || middle is < 0 or > 7 || low is < 0 or > 7)
            throw new FormatException("Invalid bytea escape.");
        return (byte)((high * 64) + (middle * 8) + low);
    }
}

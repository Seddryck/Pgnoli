using System.Text;

namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class ByteaTypeHandler : BaseTextTypeHandler<byte[]>
{
    protected override string Convert(byte[] value) => @"\x" + System.Convert.ToHexString(value).ToLowerInvariant();

    protected override byte[] Parse(string value)
    {
        if (value.StartsWith(@"\x", StringComparison.Ordinal))
        {
            var hex = new StringBuilder();
            foreach (char c in value.AsSpan(2))
            {
                if (c is ' ' or '\t' or '\r' or '\n' && hex.Length % 2 == 0)
                    continue;
                hex.Append(c);
            }
            return System.Convert.FromHexString(hex.ToString());
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        int count = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != '\\')
                bytes[count++] = bytes[i];
            else if (++i < bytes.Length && bytes[i] == '\\')
                bytes[count++] = (byte)'\\';
            else if (i + 2 < bytes.Length && bytes[i] - '0' is >= 0 and <= 3
                && bytes[i+1] - '0' is >= 0 and <= 7 && bytes[i+2] - '0' is >= 0 and <= 7)
            {
                bytes[count++] = (byte)((bytes[i] - '0') * 64 + (bytes[i+1] - '0') * 8 + bytes[i+2] - '0');
                i += 2;
            }
            else
                throw new FormatException("Invalid bytea escape.");
        }
        return bytes[..count];
    }
}

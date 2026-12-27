using System.Buffers.Binary;
using System.Globalization;

namespace Pgnoli.Types.TypeHandlers;

internal static class MoneyCodec
{
    internal static string Format(PgMoney value)
        => (value.MinorUnits / 100m).ToString("$#,##0.00;-$#,##0.00", CultureInfo.InvariantCulture);

    internal static PgMoney Parse(string text)
    {
        bool negative = text.StartsWith("-$", StringComparison.Ordinal);
        const NumberStyles styles = NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands;
        if ((negative || text.StartsWith('$'))
            && decimal.TryParse(text.AsSpan(negative ? 2 : 1), styles, CultureInfo.InvariantCulture, out var amount))
        {
            var value = new PgMoney(checked((long)(amount * (negative ? -100m : 100m))));
            // Decimal parsing alone accepts irregular grouping and extra fractional digits.
            if (Format(value) == text)
                return value;
        }
        throw new FormatException("Expected PostgreSQL C-locale money text.");
    }

    internal static byte[] Encode(PgMoney value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value.MinorUnits);
        return bytes;
    }
}

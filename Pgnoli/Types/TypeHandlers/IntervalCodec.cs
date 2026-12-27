using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Pgnoli.Types.TypeHandlers;

internal static class IntervalCodec
{
    // IntervalStyle=postgres emits independently signed units, omitting zero components.
    private static readonly Regex Pattern = new(
        @"\A(?:(?<years>[+-]?[0-9]+) years?(?: |\z))?" +
        @"(?:(?<months>[+-]?[0-9]+) mons?(?: |\z))?" +
        @"(?:(?<days>[+-]?[0-9]+) days?(?: |\z))?" +
        @"(?:(?<sign>[+-]?)(?<hours>[0-9]+):(?<minutes>[0-5][0-9]):(?<seconds>[0-5][0-9])(?:\.(?<fraction>[0-9]{1,6}))?)?\z",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static PgInterval Parse(string text)
    {
        var match = Pattern.Match(text);
        if (!match.Success || text.Length == 0)
            throw new FormatException("Expected a PostgreSQL postgres-style interval.");

        int Part(string name) => match.Groups[name].Success
            ? int.Parse(match.Groups[name].Value, CultureInfo.InvariantCulture) : 0;
        var months = checked((int)((Part("years") * 12L) + Part("months")));
        var fraction = int.Parse(match.Groups["fraction"].Value.PadRight(6, '0'), CultureInfo.InvariantCulture);
        var seconds = (Part("hours") * 3600m) + (Part("minutes") * 60) + Part("seconds");
        var micros = (seconds * 1000000) + fraction;
        return new(months, Part("days"), (long)(match.Groups["sign"].Value == "-" ? -micros : micros));
    }

    public static string Format(PgInterval value)
    {
        var us = Math.Abs((decimal)value.Microseconds);
        var hours = decimal.Truncate(us / 3600000000);
        var minutes = decimal.Truncate(us / 60000000) % 60;
        var seconds = (us % 60000000) / 1000000;
        var sign = value.Microseconds < 0 ? "-" : "+";
        return FormattableString.Invariant($"{value.Months} mons {value.Days:+0;-0;0} days {sign}{hours:00}:{minutes:00}:{seconds:00.######}");
    }

    public static byte[] Encode(PgInterval value)
    {
        var bytes = new byte[16];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value.Microseconds);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8), value.Days);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(12), value.Months);
        return bytes;
    }

    public static PgInterval Decode(byte[] bytes)
        => new(BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(12)),
            BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(8)), BinaryPrimitives.ReadInt64BigEndian(bytes));
}

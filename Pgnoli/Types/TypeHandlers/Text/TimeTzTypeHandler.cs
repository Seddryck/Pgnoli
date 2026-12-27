using System.Globalization;
using System.Text.RegularExpressions;

namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class TimeTzTypeHandler : BaseTextTypeHandler<DateTimeOffset>
{
    protected override string Convert(DateTimeOffset value)
        => value.ToString("HH:mm:ss.FFFFFFzzz", CultureInfo.InvariantCulture);

    protected override DateTimeOffset Parse(string value)
    {
        if (!Regex.IsMatch(value, @"\A[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,6})?[+-][0-9]{2}(?::[0-9]{2})?\z"))
            throw new FormatException("Expected a time with an explicit UTC offset.");
        if (value[^3] is '+' or '-')
            value += ":00";
        return DateTimeOffset.ParseExact("2000-01-01 " + value, "yyyy-MM-dd HH:mm:ss.FFFFFFzzz",
            CultureInfo.InvariantCulture);
    }
}

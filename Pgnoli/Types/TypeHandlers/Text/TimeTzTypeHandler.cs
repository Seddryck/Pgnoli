using System.Globalization;

namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class TimeTzTypeHandler : BaseTextTypeHandler<DateTimeOffset>
{
    protected override string Convert(DateTimeOffset value)
        => value.ToString("HH:mm:ss.FFFFFFzzz", CultureInfo.InvariantCulture);

    protected override DateTimeOffset Parse(string value)
        => DateTimeOffset.Parse("2000-01-01 " + value, CultureInfo.InvariantCulture);
}

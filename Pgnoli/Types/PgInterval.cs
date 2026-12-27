namespace Pgnoli.Types;

/// <summary>PostgreSQL stores the three signed interval components independently.</summary>
public readonly record struct PgInterval(int Months, int Days, long Microseconds)
{
    public static PgInterval FromTimeSpan(TimeSpan value)
        => new(0, value.Days, (value.Ticks % TimeSpan.TicksPerDay) / 10);

    public TimeSpan ToTimeSpan()
        => Months == 0 ? new TimeSpan(checked((Days * TimeSpan.TicksPerDay) + (Microseconds * 10)))
            : throw new InvalidCastException("Calendar months have no fixed TimeSpan duration.");
}

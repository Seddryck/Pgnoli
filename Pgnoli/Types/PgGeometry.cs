namespace Pgnoli.Types;

public readonly record struct PgPoint(double X, double Y);
public readonly record struct PgLine(double A, double B, double C);
public readonly record struct PgLineSegment(PgPoint Start, PgPoint End);
public readonly record struct PgBox(PgPoint High, PgPoint Low);
public readonly record struct PgCircle(PgPoint Center, double Radius);

public sealed record PgPath
{
    public bool IsClosed { get; }
    public IReadOnlyList<PgPoint> Points { get; }

    public PgPath(IEnumerable<PgPoint> points, bool isClosed)
    {
        Points = Array.AsReadOnly(points.ToArray());
        if (Points.Count == 0)
            throw new ArgumentException("A path needs at least one point.", nameof(points));
        IsClosed = isClosed;
    }

    public bool Equals(PgPath? other)
        => other != null && IsClosed == other.IsClosed && Points.SequenceEqual(other.Points);

    public override int GetHashCode() => HashCode.Combine(IsClosed, Points.Count, Points[0]);
}

public sealed record PgPolygon
{
    public IReadOnlyList<PgPoint> Points { get; }

    public PgPolygon(IEnumerable<PgPoint> points)
    {
        Points = Array.AsReadOnly(points.ToArray());
        if (Points.Count == 0)
            throw new ArgumentException("A polygon needs at least one point.", nameof(points));
    }

    public bool Equals(PgPolygon? other) => other != null && Points.SequenceEqual(other.Points);

    public override int GetHashCode() => HashCode.Combine(Points.Count, Points[0]);
}

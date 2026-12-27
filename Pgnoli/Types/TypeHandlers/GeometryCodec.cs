using System.Buffers.Binary;
using System.Globalization;

namespace Pgnoli.Types.TypeHandlers;

internal static class GeometryCodec
{
    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Point(PgPoint p) => $"({Number(p.X)},{Number(p.Y)})";

    internal static string Format<T>(T value) => value switch
    {
        PgPoint p => Point(p),
        PgLine l when l.A != 0 || l.B != 0 => $"{{{Number(l.A)},{Number(l.B)},{Number(l.C)}}}",
        PgLineSegment s => $"[{Point(s.Start)},{Point(s.End)}]",
        PgBox b => $"{Point(b.High)},{Point(b.Low)}",
        PgCircle c when !(c.Radius < 0) => $"<{Point(c.Center)},{Number(c.Radius)}>",
        PgPath p => Points(p.Points, p.IsClosed),
        PgPolygon p => Points(p.Points, true),
        _ => throw new FormatException("Invalid geometry.")
    };

    private static string Points(IEnumerable<PgPoint> points, bool closed)
    {
        string body = string.Join(",", points.Select(Point));
        return closed ? $"({body})" : $"[{body}]";
    }

    internal static byte[] Encode<T>(T value) => value switch
    {
        PgPoint p => Coordinates(p.X, p.Y),
        PgLine l when l.A != 0 || l.B != 0 => Coordinates(l.A, l.B, l.C),
        PgLineSegment s => Coordinates(s.Start.X, s.Start.Y, s.End.X, s.End.Y),
        PgBox b => Coordinates(b.High.X, b.High.Y, b.Low.X, b.Low.Y),
        PgCircle c when !(c.Radius < 0) => Coordinates(c.Center.X, c.Center.Y, c.Radius),
        PgPath p => EncodePoints(p.Points, p.IsClosed),
        PgPolygon p => EncodePoints(p.Points, null),
        _ => throw new InvalidDataException("Invalid geometry.")
    };

    private static byte[] Coordinates(params double[] values)
    {
        var bytes = new byte[values.Length * sizeof(double)];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteDoubleBigEndian(bytes.AsSpan(i * sizeof(double)), values[i]);
        return bytes;
    }

    private static byte[] EncodePoints(IReadOnlyList<PgPoint> points, bool? closed)
    {
        int header = closed.HasValue ? 5 : 4;
        var bytes = new byte[checked(header + (points.Count * 16))];
        if (closed.HasValue)
            bytes[0] = closed.Value ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(header - 4), points.Count);
        int offset = header;
        foreach (var point in points)
        {
            BinaryPrimitives.WriteDoubleBigEndian(bytes.AsSpan(offset), point.X);
            BinaryPrimitives.WriteDoubleBigEndian(bytes.AsSpan(offset + 8), point.Y);
            offset += 16;
        }
        return bytes;
    }

    internal static PgLine DecodeLine(byte[] bytes)
    {
        var line = new PgLine(NumberAt(bytes, 0), NumberAt(bytes, 8), NumberAt(bytes, 16));
        return line.A == 0 && line.B == 0 ? throw new InvalidDataException("Invalid line.") : line;
    }

    internal static PgCircle DecodeCircle(byte[] bytes)
    {
        double radius = NumberAt(bytes, 16);
        return radius < 0 ? throw new InvalidDataException("Negative radius.") : new PgCircle(PointAt(bytes, 0), radius);
    }

    private static double NumberAt(byte[] bytes, int offset)
        => BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(offset));

    internal static PgPoint PointAt(byte[] bytes, int offset)
        => new(NumberAt(bytes, offset), NumberAt(bytes, offset + 8));

    internal static PgPoint[] DecodePoints(byte[] bytes, bool path)
    {
        int header = path ? 5 : 4;
        if (bytes.Length < header || (path && bytes[0] > 1))
            throw new InvalidDataException("Invalid path or polygon header.");
        int count = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(header - 4));
        if (count < 1 || bytes.Length - header != count * 16L)
            throw new InvalidDataException("Invalid point count.");
        var points = new PgPoint[count];
        for (int i = 0; i < count; i++)
            points[i] = PointAt(bytes, header + (i * 16));
        return points;
    }
}

internal sealed class GeometryParser
{
    private readonly string text;
    private int index;

    internal GeometryParser(string text) => this.text = PgTypeRegistry.ValidateText(text);

    private bool Take(char c)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        if (index >= text.Length || text[index] != c)
            return false;
        index++;
        return true;
    }

    internal void Expect(char c)
    {
        if (!Take(c))
            throw new FormatException($"Expected '{c}'.");
    }

    internal void End()
    {
        if (!string.IsNullOrWhiteSpace(text[index..]))
            throw new FormatException("Trailing geometry text.");
    }

    private double Number()
    {
        int start = index;
        while (index < text.Length && text[index] is not (',' or ')' or '}' or '>'))
            index++;
        var token = text.AsSpan(start, index - start).Trim();
        if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double result)
            || (double.IsInfinity(result) && !token.EndsWith("Infinity", StringComparison.OrdinalIgnoreCase)))
            throw new FormatException("Invalid coordinate.");
        return result;
    }

    internal PgPoint Point()
    {
        Expect('(');
        double x = Number();
        Expect(',');
        double y = Number();
        Expect(')');
        return new PgPoint(x, y);
    }

    internal PgLine Line()
    {
        Expect('{');
        double a = Number();
        Expect(',');
        double b = Number();
        Expect(',');
        double c = Number();
        Expect('}');
        if (a == 0 && b == 0)
            throw new FormatException("A and B cannot both be zero.");
        return new PgLine(a, b, c);
    }

    internal PgCircle Circle()
    {
        Expect('<');
        var center = Point();
        Expect(',');
        double radius = Number();
        Expect('>');
        if (radius < 0)
            throw new FormatException("Negative radius.");
        return new PgCircle(center, radius);
    }

    internal PgBox Box()
    {
        var high = Point();
        Expect(',');
        return new PgBox(high, Point());
    }

    internal PgLineSegment Segment()
    {
        Expect('[');
        var start = Point();
        Expect(',');
        var end = Point();
        Expect(']');
        return new PgLineSegment(start, end);
    }

    internal PgPath Path()
    {
        bool closed = Take('(');
        if (!closed)
            Expect('[');
        return new PgPath(Points(closed ? ')' : ']'), closed);
    }

    internal PgPolygon Polygon()
    {
        Expect('(');
        return new PgPolygon(Points(')'));
    }

    private List<PgPoint> Points(char end)
    {
        var points = new List<PgPoint>();
        do { points.Add(Point()); } while (Take(','));
        Expect(end);
        return points;
    }
}

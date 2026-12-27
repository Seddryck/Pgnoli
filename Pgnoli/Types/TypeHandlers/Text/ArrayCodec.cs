using System.Globalization;
using System.Text;

namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class ArrayCodec
{
    private readonly int elementOid;
    private readonly ITypeHandler element;
    private readonly char delimiter;

    internal ArrayCodec(int elementOid, ITypeHandler element, char delimiter)
        => (this.elementOid, this.element, this.delimiter) = (elementOid, element, delimiter);

    internal string Format(PgArray value)
    {
        if (value.ElementOid != elementOid)
            throw new InvalidCastException($"Expected array element OID {elementOid}.");
        if (value.Dimensions.Count == 0)
            return "{}";

        var output = new StringBuilder();
        if (value.LowerBounds.Any(b => b != 1))
        {
            for (int i = 0; i < value.Dimensions.Count; i++)
            {
                int lower = value.LowerBounds[i];
                output.Append(CultureInfo.InvariantCulture, $"[{lower}:{lower + value.Dimensions[i] - 1}]");
            }
            output.Append('=');
        }

        int index = 0;
        var field = new Buffer(new MessageWriter());
        WriteLevel(0);
        return output.ToString();

        void WriteLevel(int depth)
        {
            output.Append('{');
            for (int i = 0; i < value.Dimensions[depth]; i++)
            {
                if (i > 0)
                    output.Append(delimiter);
                if (depth + 1 < value.Dimensions.Count)
                    WriteLevel(depth + 1);
                else if (value.Values[index++] is { } item)
                    WriteElement(output, item, ref field);
                else
                    output.Append("NULL");
            }
            output.Append('}');
        }
    }

    private void WriteElement(StringBuilder output, object item, ref Buffer field)
    {
        field.Reset();
        element.Write(item, ref field);
        int size = field.Position - sizeof(int);
        field.Reset();
        if (field.ReadInt() != size)
            throw new InvalidDataException("Invalid text element length.");
        string token = PgTypeRegistry.Utf8.GetString(field.GetBytes(), sizeof(int), size);
        if (token.Length == 0 || IsNull(token) || token.Any(c => Space(c) || c == delimiter || c is '{' or '}' or '"' or '\\'))
            output.Append('"').Append(token.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
        else
            output.Append(token);
    }

    private static bool Space(char c) => c is ' ' or '\t' or '\r' or '\n' or '\v' or '\f';
    private static bool IsNull(string token) => token.Equals("NULL", StringComparison.OrdinalIgnoreCase);

    internal PgArray Parse(string text) => new Parser(text, element, delimiter).Read(elementOid);

    private sealed class Parser
    {
        private readonly string text;
        private readonly ITypeHandler handler;
        private readonly char delimiter;

        internal Parser(string text, ITypeHandler handler, char delimiter)
            => (this.text, this.handler, this.delimiter) = (text, handler, delimiter);

        private int position;
        private readonly List<int> dimensions = new();
        private readonly List<object?> values = new();
        private int? leafDepth;
        private char Current => position < text.Length ? text[position] : '\0';

        private void SkipSpace()
        {
            while (Space(Current))
                position++;
        }

        private bool Take(char c)
        {
            if (Current != c)
                return false;
            position++;
            return true;
        }

        private void Expect(char c)
        {
            if (!Take(c))
                throw new FormatException($"Expected '{c}' at array offset {position}.");
        }

        internal PgArray Read(int oid)
        {
            if (text.Contains('\0'))
                throw new FormatException("Unexpected NUL in array.");
            var bounds = new List<int>();
            var declared = new List<int>();
            SkipSpace();
            while (Take('['))
            {
                if (bounds.Count == PgArray.MaxRank)
                    throw new FormatException("Too many dimensions.");
                int first = Integer();
                bool range = Take(':');
                int lower = range ? first : 1;
                int upper = range ? Integer() : first;
                Expect(']');
                long size = (long)upper - lower + 1;
                if (size is <= 0 or > int.MaxValue || upper == int.MaxValue)
                    throw new FormatException("Invalid array bounds.");
                bounds.Add(lower);
                declared.Add((int)size);
                SkipSpace();
            }
            if (bounds.Count != 0)
            {
                Expect('=');
                SkipSpace();
            }
            ReadLevel(0);
            SkipSpace();
            if (position != text.Length || (bounds.Count != 0 && !declared.SequenceEqual(dimensions)))
                throw new FormatException("Unexpected array suffix or mismatched dimensions.");
            return new PgArray(oid, dimensions, values, bounds.Count == 0 ? null : bounds);
        }

        private int Integer()
        {
            int start = position;
            if (Current is '+' or '-')
                position++;
            while (Current is >= '0' and <= '9')
                position++;
            return int.Parse(text.AsSpan(start, position - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        private void ReadLevel(int depth)
        {
            if (depth == PgArray.MaxRank)
                throw new FormatException("Too many dimensions.");
            Expect('{');
            SkipSpace();
            if (depth == 0 && Take('}'))
                return;
            if (dimensions.Count == depth)
                dimensions.Add(0);
            int length = 0;
            do
            {
                SkipSpace();
                if (Current == '{')
                    ReadLevel(depth + 1);
                else
                {
                    leafDepth ??= depth;
                    if (leafDepth != depth)
                        throw new FormatException("Mixed scalar and array elements.");
                    values.Add(ReadElement());
                }
                length++;
                SkipSpace();
            } while (Take(delimiter));
            Expect('}');
            if (dimensions[depth] != 0 && dimensions[depth] != length)
                throw new FormatException("Array must be rectangular.");
            dimensions[depth] = length;
        }

        private bool AtTokenEnd(bool quoted)
            => position == text.Length || (quoted ? Current == '"' : Current == delimiter || Current == '}');

        private string ReadToken(bool quoted, out bool escaped)
        {
            escaped = false;
            var token = new StringBuilder();
            int significant = 0;
            while (!AtTokenEnd(quoted))
            {
                if (Take('\\'))
                {
                    escaped = true;
                    if (position == text.Length)
                        throw new FormatException("Incomplete array escape.");
                }
                else if (!quoted && Current is '"' or '{')
                    throw new FormatException("Unexpected character in unquoted element.");
                else if (!quoted && Space(Current))
                {
                    token.Append(text[position++]);
                    continue;
                }
                token.Append(text[position++]);
                significant = token.Length;
            }
            if (quoted)
                Expect('"');
            else if (significant == 0)
                throw new FormatException("Missing array element.");

            return token.ToString(0, significant);
        }

        private object? ReadElement()
        {
            bool quoted = Take('"');
            string value = ReadToken(quoted, out bool escaped);
            if (!quoted && !escaped && IsNull(value))
                return null;

            int size = PgTypeRegistry.Utf8.GetByteCount(value);
            var field = new Buffer(new byte[sizeof(int) + size]);
            field.WriteInt(size);
            field.WriteString(value);
            field.Reset();
            var result = handler.Read(ref field);
            if (!field.IsEnd())
                throw new InvalidDataException("Incomplete text element read.");
            return result;
        }
    }
}

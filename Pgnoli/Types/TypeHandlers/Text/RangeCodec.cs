using System.Text;

namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class RangeCodec
{
    private readonly int subtypeOid;
    private readonly ITypeHandler subtype;

    internal RangeCodec(int subtypeOid, ITypeHandler subtype)
        => (this.subtypeOid, this.subtype) = (subtypeOid, subtype);

    internal string Format(PgRange range)
    {
        CheckSubtype(range.SubtypeOid);
        if (range.IsEmpty)
            return "empty";
        return (range.LowerInclusive ? "[" : "(") + Bound(range.Lower) + "," +
            Bound(range.Upper) + (range.UpperInclusive ? "]" : ")");
    }

    internal string FormatMany(PgMultirange value)
    {
        CheckSubtype(value.SubtypeOid);
        return "{" + string.Join(",", value.Ranges.Select(Format)) + "}";
    }

    private void CheckSubtype(int oid)
    {
        if (oid != subtypeOid)
            throw new InvalidCastException($"Expected range subtype OID {subtypeOid}.");
    }

    private string Bound(object? value)
    {
        if (value == null)
            return "";
        var field = new Buffer(new MessageWriter());
        subtype.Write(value, ref field);
        int size = field.Position - sizeof(int);
        field.Reset();
        if (field.ReadInt() != size)
            throw new InvalidDataException("Invalid bound length.");
        string text = PgTypeRegistry.Utf8.GetString(field.GetBytes(), sizeof(int), size);
        if (text.Length != 0 && !text.Any(c => char.IsWhiteSpace(c) || c is ',' or '(' or ')' or '[' or ']' or '"' or '\\'))
            return text;
        return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\"\"") + "\"";
    }

    internal PgRange Parse(string text)
    {
        var parser = new Parser(text, subtypeOid, subtype);
        var range = parser.ReadRange();
        parser.End();
        return range;
    }

    internal PgMultirange ParseMany(string text)
    {
        var parser = new Parser(text, subtypeOid, subtype);
        var ranges = new List<PgRange>();
        parser.Expect('{');
        if (!parser.Take('}'))
        {
            do { ranges.Add(parser.ReadRange()); } while (parser.Take(','));
            parser.Expect('}');
        }
        parser.End();
        return new PgMultirange(subtypeOid, ranges);
    }

    private sealed class Parser
    {
        private readonly string text;
        private readonly int oid;
        private readonly ITypeHandler handler;
        private int index;

        internal Parser(string text, int oid, ITypeHandler handler)
            => (this.text, this.oid, this.handler) = (PgTypeRegistry.ValidateText(text), oid, handler);

        private void SkipSpace()
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
                index++;
        }

        internal bool Take(char c)
        {
            SkipSpace();
            if (index == text.Length || text[index] != c)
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
            SkipSpace();
            if (index != text.Length)
                throw new FormatException("Trailing range text.");
        }

        internal PgRange ReadRange()
        {
            SkipSpace();
            if (text.AsSpan(index).StartsWith("empty", StringComparison.OrdinalIgnoreCase))
            {
                index += 5;
                return PgRange.Empty(oid);
            }
            bool lowerInclusive = Take('[');
            if (!lowerInclusive)
                Expect('(');
            var lower = ReadBound();
            Expect(',');
            var upper = ReadBound();
            bool upperInclusive = Take(']');
            if (!upperInclusive)
                Expect(')');
            return new PgRange(oid, lower, upper, lowerInclusive, upperInclusive);
        }

        private object? ReadBound()
        {
            if (AtDelimiter)
                return null;

            string value = ReadToken();
            int size = PgTypeRegistry.Utf8.GetByteCount(value);
            var field = new Buffer(new byte[sizeof(int) + size]);
            field.WriteInt(size);
            field.WriteString(value);
            field.Reset();
            var result = handler.Read(ref field);
            if (!field.IsEnd() || result == null)
                throw new InvalidDataException("Invalid text bound.");
            return result;
        }

        private bool AtDelimiter => index == text.Length || text[index] is ',' or ')' or ']';

        private bool TakeDoubleQuote()
        {
            if (index == text.Length || text[index] != '"')
                return false;
            index++;
            return true;
        }

        private string ReadToken()
        {
            bool quoted = false;
            var token = new StringBuilder();
            while (index < text.Length)
            {
                char c = text[index];
                if (!quoted && AtDelimiter)
                    break;
                index++;
                if (c == '\\')
                {
                    if (index == text.Length)
                        throw new FormatException("Incomplete bound escape.");
                    token.Append(text[index++]);
                }
                else if (c == '"')
                {
                    if (quoted && TakeDoubleQuote())
                        token.Append('"');
                    else
                        quoted = !quoted;
                }
                else
                    token.Append(c);
            }
            if (quoted)
                throw new FormatException("Unterminated quoted bound.");
            return token.ToString();
        }
    }
}

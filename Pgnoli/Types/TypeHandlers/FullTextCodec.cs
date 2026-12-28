namespace Pgnoli.Types.TypeHandlers;

internal static class FullTextCodec
{
    internal const int MaxDepth = 256;
    internal const int MaxNodes = 32767;
    internal const int MaxLexemeBytes = 2047;
    internal const int MaxPositions = 256;

    internal static byte[] Lexeme(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Contains('\0') || PgTypeRegistry.Utf8.GetByteCount(text) > MaxLexemeBytes)
            throw new FormatException("Expected a lexeme of 1 to 2047 UTF-8 bytes without NUL.");
        return PgTypeRegistry.Utf8.GetBytes(text);
    }

    internal static void Validate(PgTsVector vector)
    {
        var validator = new VectorValidator();
        foreach (var entry in vector.Lexemes)
            validator.Add(entry);
    }

    internal sealed class VectorValidator
    {
        private byte[] previous = Array.Empty<byte>();
        private int size;

        internal void Add(PgTsLexeme entry)
        {
            var bytes = Lexeme(entry.Text);
            if (previous.AsSpan().SequenceCompareTo(bytes) >= 0)
                throw new FormatException("Expected unique lexemes in UTF-8 byte order.");
            previous = bytes;
            if (entry.Positions.Count > MaxPositions)
                throw new FormatException("Too many positions.");
            size += bytes.Length;
            if (entry.Positions.Count != 0)
                size += (size & 1) + 2 + (2 * entry.Positions.Count);
            if (size >= 1 << 20)
                throw new FormatException("Vector data exceeds the PostgreSQL size limit.");

            int last = 0;
            foreach (var position in entry.Positions)
            {
                if (position.Position <= last || position.Position > 16383 || position.Weight is < 'A' or > 'D')
                    throw new FormatException("Invalid or unordered weighted position.");
                last = position.Position;
            }
        }
    }

    internal static void AddOperand(ref int size, string word)
    {
        size += Lexeme(word).Length + 1;
        if (size >= 1 << 20) throw new FormatException("Too much query operand data.");
    }

    internal static int Validate(PgTsQuery query)
    {
        int count = 0, size = 0;
        if (query.Root != null) Visit(query.Root, 1);
        return count;

        void Visit(PgTsQuery.Node node, int depth)
        {
            if (++count > MaxNodes || depth > MaxDepth)
                throw new FormatException("Query exceeds node or depth limit.");
            switch (node)
            {
                case PgTsQuery.Term term when (byte)term.Weights <= 15:
                    AddOperand(ref size, term.Text);
                    break;
                case PgTsQuery.Not not:
                    Visit(not.Operand, depth + 1);
                    break;
                case PgTsQuery.And and:
                    Visit(and.Left, depth + 1);
                    Visit(and.Right, depth + 1);
                    break;
                case PgTsQuery.Or or:
                    Visit(or.Left, depth + 1);
                    Visit(or.Right, depth + 1);
                    break;
                case PgTsQuery.Phrase phrase when phrase.Distance is >= 0 and <= 16384:
                    Visit(phrase.Left, depth + 1);
                    Visit(phrase.Right, depth + 1);
                    break;
                default:
                    throw new FormatException("Invalid query node.");
            }
        }
    }
}

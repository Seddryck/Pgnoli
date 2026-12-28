using static Pgnoli.Types.PgTsQuery;

namespace Pgnoli.Types.TypeHandlers.Binary;

internal static class FullTextBinary
{
    internal static byte[] Encode(PgTsVector vector)
    {
        FullTextCodec.Validate(vector);
        var output = new Buffer(new MessageWriter());
        output.WriteInt(vector.Lexemes.Count);
        foreach (var entry in vector.Lexemes)
        {
            output.WriteString(entry.Text);
            output.WriteByte(0);
            output.WriteShort((short)entry.Positions.Count);
            foreach (var p in entry.Positions)
                output.WriteUInt16((ushort)(p.Position | (('D' - p.Weight) << 14)));
        }
        return output.GetBytes()[..output.Position];
    }

    private static void Require(Buffer input, int length)
    {
        if (input.Length - input.Position < length)
            throw new InvalidDataException("Truncated full-text payload.");
    }

    private static string ReadLexeme(Buffer input)
    {
        int length = input.GetBytes().AsSpan(input.Position).IndexOf((byte)0);
        if (length is < 1 or > 2047)
            throw new InvalidDataException("Invalid or unterminated lexeme.");
        var text = PgTypeRegistry.Utf8.GetString(input.GetBytes(), input.Position, length);
        input.Forward(length + 1);
        return text;
    }

    internal static PgTsVector DecodeVector(byte[] bytes)
    {
        var input = new Buffer(bytes);
        Require(input, 4);
        int count = input.ReadInt();
        if (count < 0 || count >= 1 << 20 || count > (bytes.Length - 4) / 4)
            throw new InvalidDataException("Invalid lexeme count.");
        var entries = new PgTsLexeme[count];
        for (int i = 0; i < count; i++)
        {
            string text = ReadLexeme(input);
            Require(input, 2);
            int length = input.ReadShort();
            if (length is < 0 or > FullTextCodec.MaxPositions)
                throw new InvalidDataException("Invalid position count.");
            Require(input, length * 2);
            var positions = new PgTsPosition[length];
            for (int j = 0; j < length; j++)
            {
                int bits = input.ReadUInt16();
                positions[j] = new PgTsPosition(bits & 0x3fff, (char)('D' - (bits >> 14)));
            }
            entries[i] = new PgTsLexeme(text, positions);
        }
        if (!input.IsEnd()) throw new InvalidDataException("Trailing vector data.");
        var result = new PgTsVector(entries);
        try { FullTextCodec.Validate(result); }
        catch (FormatException ex) { throw new InvalidDataException("Invalid vector.", ex); }
        return result;
    }

    internal static byte[] Encode(PgTsQuery query)
    {
        var output = new Buffer(new MessageWriter());
        output.WriteInt(FullTextCodec.Validate(query));
        if (query.Root != null) Write(query.Root);
        return output.GetBytes()[..output.Position];

        void Write(Node node)
        {
            if (node is Term term)
            {
                output.WriteByte(1);
                output.WriteByte((byte)term.Weights);
                output.WriteByte(term.Prefix ? (byte)1 : (byte)0);
                output.WriteString(term.Text);
                output.WriteByte(0);
                return;
            }

            // PostgreSQL transmits prefix notation with the right subtree first.
            output.WriteByte(2);
            switch (node)
            {
                case Not negation:
                    output.WriteByte(1);
                    Write(negation.Operand);
                    break;
                case And conjunction:
                    output.WriteByte(2);
                    Write(conjunction.Right);
                    Write(conjunction.Left);
                    break;
                case Or disjunction:
                    output.WriteByte(3);
                    Write(disjunction.Right);
                    Write(disjunction.Left);
                    break;
                case Phrase phrase:
                    output.WriteByte(4);
                    output.WriteShort((short)phrase.Distance);
                    Write(phrase.Right);
                    Write(phrase.Left);
                    break;
            }
        }
    }

    internal static PgTsQuery DecodeQuery(byte[] bytes)
    {
        var input = new Buffer(bytes);
        Require(input, 4);
        int remaining = input.ReadInt();
        if (remaining is < 0 or > FullTextCodec.MaxNodes)
            throw new InvalidDataException("Invalid query node count.");
        var query = new PgTsQuery(remaining == 0 ? null : ReadNode(input, ref remaining, 1));
        if (!input.IsEnd() || remaining != 0)
            throw new InvalidDataException("Query node count or length mismatch.");
        try { FullTextCodec.Validate(query); }
        catch (FormatException ex) { throw new InvalidDataException("Invalid query.", ex); }
        return query;
    }

    private static Term ReadTerm(Buffer input, byte code)
    {
        Require(input, 1);
        byte prefix = input.ReadByte();
        if (code > 15 || prefix > 1)
            throw new InvalidDataException("Invalid query flags.");
        return new Term(ReadLexeme(input), (PgTsWeights)code, prefix == 1);
    }

    private static Node ReadNode(Buffer input, ref int remaining, int depth)
    {
        if (remaining-- <= 0 || depth > FullTextCodec.MaxDepth)
            throw new InvalidDataException("Missing query node or excessive depth.");
        Require(input, 2);
        byte tag = input.ReadByte();
        byte code = input.ReadByte();
        if (tag == 1) return ReadTerm(input, code);
        if (tag != 2 || code is < 1 or > 4)
            throw new InvalidDataException("Unknown query operator or node tag.");
        if (code == 1) return new Not(ReadNode(input, ref remaining, depth + 1));
        if (code == 4) Require(input, 2);
        int distance = code == 4 ? input.ReadShort() : 0;
        var right = ReadNode(input, ref remaining, depth + 1);
        var left = ReadNode(input, ref remaining, depth + 1);
        return code switch
        {
            2 => new And(left, right),
            3 => new Or(left, right),
            _ => new Phrase(left, right, distance)
        };
    }
}

using System.Globalization;
using System.Text;
using static Pgnoli.Types.PgTsQuery;

namespace Pgnoli.Types.TypeHandlers.Text;

internal sealed class FullTextParser
{
    private readonly string text;
    private int pos;
    private int nodes;
    private int operandBytes;
    private char Current => pos < text.Length ? text[pos] : '\0';

    private FullTextParser(string text) => this.text = PgTypeRegistry.ValidateText(text);

    private static string Quote(string value)
        => "'" + value.Replace("\\", "\\\\").Replace("'", "''") + "'";

    internal static string Format(PgTsVector vector)
    {
        FullTextCodec.Validate(vector);
        var result = new StringBuilder();
        foreach (var entry in vector.Lexemes)
        {
            if (result.Length != 0) result.Append(' ');
            result.Append(Quote(entry.Text));
            char separator = ':';
            foreach (var p in entry.Positions)
            {
                result.Append(separator).Append(p.Position.ToString(CultureInfo.InvariantCulture));
                if (p.Weight != 'D') result.Append(p.Weight);
                separator = ',';
            }
        }
        return result.ToString();
    }

    internal static string Format(PgTsQuery query)
    {
        FullTextCodec.Validate(query);
        var result = new StringBuilder();
        if (query.Root != null) Write(query.Root, 0);
        return result.ToString();

        void Write(Node node, int minimum)
        {
            int precedence = node switch { Or => 1, And => 2, Phrase => 3, Not => 4, _ => 5 };
            if (precedence < minimum) result.Append("( ");
            switch (node)
            {
                case Term term:
                    result.Append(Quote(term.Text));
                    if (term.Prefix || term.Weights != 0) result.Append(':');
                    if (term.Prefix) result.Append('*');
                    foreach (char weight in "ABCD")
                        if (((int)term.Weights & (1 << ('D' - weight))) != 0) result.Append(weight);
                    break;
                case Not negation:
                    result.Append('!');
                    Write(negation.Operand, precedence);
                    break;
                case And conjunction:
                    Write(conjunction.Left, precedence);
                    result.Append(" & ");
                    Write(conjunction.Right, precedence + 1);
                    break;
                case Or disjunction:
                    Write(disjunction.Left, precedence);
                    result.Append(" | ");
                    Write(disjunction.Right, precedence + 1);
                    break;
                case Phrase phrase:
                    Write(phrase.Left, precedence);
                    result.Append(" <").Append(phrase.Distance == 1 ? "-" :
                        phrase.Distance.ToString(CultureInfo.InvariantCulture)).Append("> ");
                    Write(phrase.Right, precedence + 1);
                    break;
            }
            if (precedence < minimum) result.Append(" )");
        }
    }

    private bool Take(char c)
    {
        if (Current != c) return false;
        pos++;
        return true;
    }

    private void SkipSpace()
    {
        while (char.IsWhiteSpace(Current)) pos++;
    }

    private int Number()
    {
        int start = pos;
        while (Current is >= '0' and <= '9') pos++;
        if (!int.TryParse(text.AsSpan(start, pos - start), NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            throw new FormatException("Expected a non-negative integer.");
        return n;
    }

    private bool IsDelimiter(bool query)
        => char.IsWhiteSpace(Current) || Current == ':' || (query && "!&|()<>".Contains(Current));

    private string ReadLexeme(bool query)
    {
        bool quoted = Take('\'');
        var result = new StringBuilder();
        while (Current != '\0')
        {
            if (result.Length > FullTextCodec.MaxLexemeBytes)
                throw new FormatException("Lexeme too long.");
            if (Take('\\'))
            {
                if (Current == '\0') throw new FormatException("Incomplete lexeme escape.");
                result.Append(text[pos++]);
            }
            else if (quoted && Take('\''))
            {
                if (!Take('\'')) return result.ToString();
                result.Append('\'');
            }
            else if (!quoted && IsDelimiter(query))
                break;
            else
                result.Append(text[pos++]);
        }
        if (quoted || result.Length == 0) throw new FormatException("Expected a complete lexeme.");
        return result.ToString();
    }

    internal static PgTsVector ParseVector(string text)
    {
        var parser = new FullTextParser(text);
        var entries = new List<PgTsLexeme>();
        var validator = new FullTextCodec.VectorValidator();
        parser.SkipSpace();
        while (parser.Current != '\0')
        {
            string word = parser.ReadLexeme(false);
            var positions = new List<PgTsPosition>();
            if (parser.Take(':'))
            {
                do
                {
                    int number = parser.Number();
                    char weight = char.ToUpperInvariant(parser.Current);
                    if (weight is >= 'A' and <= 'D') parser.pos++;
                    else weight = parser.Take('*') ? 'A' : 'D';
                    positions.Add(new PgTsPosition(number, weight));
                    if (positions.Count > FullTextCodec.MaxPositions)
                        throw new FormatException("Too many positions.");
                } while (parser.Take(','));
            }
            if (parser.Current != '\0' && !char.IsWhiteSpace(parser.Current))
                throw new FormatException("Expected space between lexemes.");
            var entry = new PgTsLexeme(word, positions.ToArray());
            validator.Add(entry);
            entries.Add(entry);
            parser.SkipSpace();
        }
        return new PgTsVector(entries.ToArray());
    }

    internal static PgTsQuery ParseQuery(string text)
    {
        var parser = new FullTextParser(text);
        parser.SkipSpace();
        var query = new PgTsQuery(parser.Current == '\0' ? null : parser.Expression(1, 1).Value);
        if (parser.Current != '\0') throw new FormatException("Unexpected query suffix.");
        FullTextCodec.Validate(query);
        return query;
    }

    private void CountNode()
    {
        if (++nodes > FullTextCodec.MaxNodes) throw new FormatException("Too many query nodes.");
    }

    private static int ParentHeight(int childHeight)
    {
        if (childHeight >= FullTextCodec.MaxDepth) throw new FormatException("Query nesting limit exceeded.");
        return childHeight + 1;
    }

    private (Node Value, int Height) Expression(int minimum, int depth)
    {
        // The formatter may add one grouping pair per tree level.
        if (depth > 2 * FullTextCodec.MaxDepth) throw new FormatException("Query nesting limit exceeded.");
        var (left, height) = ReadOperand(depth);
        while (true)
        {
            SkipSpace();
            int precedence = Current switch { '|' => 1, '&' => 2, '<' => 3, _ => 0 };
            if (precedence < minimum) return (left, height);
            CountNode();
            pos++;
            int distance = precedence == 3 ? ReadDistance() : 1;
            var (right, rightHeight) = Expression(precedence + 1, depth + 1);
            height = ParentHeight(Math.Max(height, rightHeight));
            left = precedence switch
            {
                1 => new Or(left, right),
                2 => new And(left, right),
                _ => new Phrase(left, right, distance)
            };
        }
    }

    private (Node Value, int Height) ReadOperand(int depth)
    {
        SkipSpace();
        if (Take('('))
        {
            var group = Expression(1, depth + 1);
            if (!Take(')')) throw new FormatException("Unclosed query group.");
            return group;
        }

        CountNode();
        if (!Take('!')) return (ReadTerm(), 1);
        var operand = Expression(4, depth + 1);
        return (new Not(operand.Value), ParentHeight(operand.Height));
    }

    private int ReadDistance()
    {
        int distance = Take('-') ? 1 : Number();
        if (!Take('>')) throw new FormatException("Incomplete phrase operator.");
        return distance;
    }

    private Term ReadTerm()
    {
        var word = ReadLexeme(true);
        FullTextCodec.AddOperand(ref operandBytes, word);
        bool prefix = false;
        var weights = PgTsWeights.None;
        if (Take(':'))
        {
            while (true)
            {
                char weight = char.ToUpperInvariant(Current);
                if (Take('*')) prefix = true;
                else if (weight is >= 'A' and <= 'D')
                {
                    weights |= (PgTsWeights)(1 << ('D' - weight));
                    pos++;
                }
                else break;
            }
            if (!prefix && weights == 0) throw new FormatException("Missing query modifiers.");
        }
        return new Term(word, weights, prefix);
    }
}

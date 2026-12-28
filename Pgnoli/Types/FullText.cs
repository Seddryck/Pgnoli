namespace Pgnoli.Types;

/// <summary>A position from 1 to 16383 with a single weight.</summary>
public readonly record struct PgTsPosition(int Position, char Weight = 'D');

public sealed class PgTsLexeme
{
    public string Text { get; }
    public IReadOnlyList<PgTsPosition> Positions { get; }

    public PgTsLexeme(string text, params PgTsPosition[] positions)
    {
        Text = text;
        Positions = Array.AsReadOnly(positions.ToArray());
    }
}

/// <summary>Lexemes in ascending UTF-8 byte order with strictly increasing positions.</summary>
public sealed class PgTsVector
{
    public IReadOnlyList<PgTsLexeme> Lexemes { get; }

    public PgTsVector(params PgTsLexeme[] lexemes)
        => Lexemes = Array.AsReadOnly(lexemes.ToArray());
}

[Flags]
public enum PgTsWeights : byte
{
    None = 0, D = 1, C = 2, B = 4, A = 8
}

/// <summary>A query tree. A null root denotes the empty query.</summary>
public sealed record PgTsQuery(PgTsQuery.Node? Root)
{
    public abstract record Node;
    public sealed record Term(string Text, PgTsWeights Weights = PgTsWeights.None, bool Prefix = false) : Node;
    public sealed record Not(Node Operand) : Node;
    public sealed record And(Node Left, Node Right) : Node;
    public sealed record Or(Node Left, Node Right) : Node;
    public sealed record Phrase(Node Left, Node Right, int Distance = 1) : Node;
}

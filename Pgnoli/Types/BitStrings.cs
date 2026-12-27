namespace Pgnoli.Types;

public abstract record PgBitString
{
    public string Bits { get; }

    private protected PgBitString(string bits)
    {
        if (bits.Any(c => c != '0' && c != '1'))
            throw new FormatException("Bit strings contain only zeros and ones.");
        Bits = bits;
    }
}

public sealed record PgBit : PgBitString
{
    public PgBit(string bits) : base(bits) { }
}

public sealed record PgVarbit : PgBitString
{
    public PgVarbit(string bits) : base(bits) { }
}

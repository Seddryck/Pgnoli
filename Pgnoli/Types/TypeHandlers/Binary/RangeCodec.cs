namespace Pgnoli.Types.TypeHandlers.Binary;

internal sealed class RangeCodec
{
    private readonly int subtypeOid;
    private readonly ITypeHandler subtype;

    internal RangeCodec(int subtypeOid, ITypeHandler subtype)
        => (this.subtypeOid, this.subtype) = (subtypeOid, subtype);

    private const byte Empty = 1, LowerInclusive = 2, UpperInclusive = 4, LowerInfinite = 8, UpperInfinite = 16;

    internal byte[] Encode(PgRange range)
    {
        if (range.SubtypeOid != subtypeOid)
            throw new InvalidCastException($"Expected range subtype OID {subtypeOid}.");
        if (range.IsEmpty)
            return new[] { Empty };

        var output = new Buffer(new MessageWriter());
        int lower = range.Lower == null ? LowerInfinite : range.LowerInclusive ? LowerInclusive : 0;
        int upper = range.Upper == null ? UpperInfinite : range.UpperInclusive ? UpperInclusive : 0;
        output.WriteByte((byte)(lower | upper));
        if (range.Lower != null)
            subtype.Write(range.Lower, ref output);
        if (range.Upper != null)
            subtype.Write(range.Upper, ref output);
        return output.GetBytes()[..output.Position];
    }

    internal PgRange Decode(byte[] payload)
    {
        if (payload.Length == 0)
            throw new InvalidDataException("Missing range flags.");
        var input = new Buffer(payload);
        byte flags = input.ReadByte();
        if (flags == Empty && input.IsEnd())
            return PgRange.Empty(subtypeOid);
        bool Has(int mask) => (flags & mask) != 0;
        if (Has(0xe0 | Empty) || (Has(LowerInfinite) && Has(LowerInclusive)) ||
            (Has(UpperInfinite) && Has(UpperInclusive)))
            throw new InvalidDataException("Invalid range flags.");

        var lower = Has(LowerInfinite) ? null : ReadField(input, subtype);
        var upper = Has(UpperInfinite) ? null : ReadField(input, subtype);
        if (!input.IsEnd())
            throw new InvalidDataException("Trailing range bytes.");
        return new PgRange(subtypeOid, lower, upper, Has(LowerInclusive), Has(UpperInclusive));
    }

    internal static object ReadField(Buffer input, ITypeHandler handler)
    {
        if (input.Length - input.Position < sizeof(int))
            throw new InvalidDataException("Missing nested field length.");
        int length = input.ReadInt();
        if (length < 0 || length > input.Length - input.Position)
            throw new InvalidDataException("Invalid nested field length.");
        int end = input.Position + length;
        input.Forward(-sizeof(int));
        var value = handler.Read(ref input);
        if (value == null || input.Position != end)
            throw new InvalidDataException("Invalid nested field.");
        return value;
    }
}

internal sealed class MultirangeCodec
{
    private readonly int subtypeOid;
    private readonly ITypeHandler range;

    internal MultirangeCodec(int subtypeOid, ITypeHandler range)
        => (this.subtypeOid, this.range) = (subtypeOid, range);

    internal byte[] Encode(PgMultirange value)
    {
        if (value.SubtypeOid != subtypeOid)
            throw new InvalidCastException($"Expected range subtype OID {subtypeOid}.");
        var output = new Buffer(new MessageWriter());
        output.WriteInt(value.Ranges.Count);
        foreach (var item in value.Ranges)
            range.Write(item, ref output);
        return output.GetBytes()[..output.Position];
    }

    internal PgMultirange Decode(byte[] payload)
    {
        if (payload.Length < sizeof(int))
            throw new InvalidDataException("Missing multirange count.");
        var input = new Buffer(payload);
        int count = input.ReadInt();
        if (count < 0 || count > (payload.Length - sizeof(int)) / (sizeof(int) + 1))
            throw new InvalidDataException("Invalid multirange count.");
        var ranges = new PgRange[count];
        for (int i = 0; i < count; i++)
            ranges[i] = (PgRange)RangeCodec.ReadField(input, range);
        if (!input.IsEnd())
            throw new InvalidDataException("Trailing multirange bytes.");
        return new PgMultirange(subtypeOid, ranges);
    }
}

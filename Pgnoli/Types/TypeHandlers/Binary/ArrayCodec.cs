namespace Pgnoli.Types.TypeHandlers.Binary;

internal sealed class ArrayCodec
{
    private readonly int elementOid;
    private readonly ITypeHandler element;

    internal ArrayCodec(int elementOid, ITypeHandler element)
        => (this.elementOid, this.element) = (elementOid, element);

    internal byte[] Encode(PgArray value)
    {
        if (value.ElementOid != elementOid)
            throw new InvalidCastException($"Expected array element OID {elementOid}.");

        var output = new Buffer(new MessageWriter());
        output.WriteInt(value.Dimensions.Count);
        output.WriteInt(value.Values.Contains(null) ? 1 : 0);
        output.WriteInt(elementOid);
        for (int i = 0; i < value.Dimensions.Count; i++)
        {
            output.WriteInt(value.Dimensions[i]);
            output.WriteInt(value.LowerBounds[i]);
        }
        foreach (var item in value.Values)
        {
            if (item is null)
                output.WriteInt(-1);
            else
                element.Write(item, ref output);
        }
        return output.GetBytes()[..output.Position];
    }

    private (int Rank, bool HasNulls) ReadHeader(Buffer input)
    {
        const int headerSize = 3 * sizeof(int);
        const int dimensionSize = 2 * sizeof(int);
        if (input.Length < headerSize)
            throw new InvalidDataException("Incomplete array header.");
        int rank = input.ReadInt();
        int flags = input.ReadInt();
        if (rank is < 0 or > PgArray.MaxRank || flags is not (0 or 1) ||
            input.ReadInt() != elementOid || input.Length < headerSize + (rank * dimensionSize))
            throw new InvalidDataException("Invalid array header or element OID.");
        return (rank, flags == 1);
    }

    internal PgArray Decode(byte[] payload)
    {
        var input = new Buffer(payload);
        var (rank, hasNulls) = ReadHeader(input);

        var dimensions = new int[rank];
        var bounds = new int[rank];
        for (int i = 0; i < rank; i++)
        {
            dimensions[i] = input.ReadInt();
            bounds[i] = input.ReadInt();
        }
        int count;
        try { count = PgArray.ElementCount(dimensions, bounds); }
        catch (ArgumentException ex) { throw new InvalidDataException("Invalid array dimensions.", ex); }

        if (count > (input.Length - input.Position) / sizeof(int))
            throw new InvalidDataException("Missing array elements.");
        var values = new object?[count];
        for (int i = 0; i < count; i++)
        {
            int length = input.ReadInt();
            if (length == -1 && hasNulls)
                continue;
            int remainingPrefixes = (count - i - 1) * sizeof(int);
            if (length < 0 || length > input.Length - input.Position - remainingPrefixes)
                throw new InvalidDataException("Invalid array element length.");
            int end = input.Position + length;
            input.Forward(-sizeof(int));
            values[i] = element.Read(ref input);
            if (input.Position != end)
                throw new InvalidDataException("Element handler consumed an unexpected number of bytes.");
        }
        if (!input.IsEnd())
            throw new InvalidDataException("Trailing array bytes.");
        return new PgArray(elementOid, dimensions, values, bounds);
    }
}

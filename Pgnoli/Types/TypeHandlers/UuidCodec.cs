namespace Pgnoli.Types.TypeHandlers;

internal static class UuidCodec
{
    // Guid's byte array uses little-endian order for the first three components.
    private static byte[] Swap(byte[] bytes)
    {
        Array.Reverse(bytes, 0, 4);
        Array.Reverse(bytes, 4, 2);
        Array.Reverse(bytes, 6, 2);
        return bytes;
    }

    public static byte[] Encode(Guid value) => Swap(value.ToByteArray());
    public static Guid Decode(byte[] bytes) => new(Swap(bytes));
}

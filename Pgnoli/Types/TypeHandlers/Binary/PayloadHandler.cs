namespace Pgnoli.Types.TypeHandlers.Binary;

internal sealed class PayloadHandler<T> : BaseBinaryTypeHandler<T>
{
    private readonly Func<T, byte[]> encode;
    private readonly Func<byte[], T> decode;
    private readonly int? size;

    public PayloadHandler(Func<T, byte[]> encode, Func<byte[], T> decode, int? size = null)
        => (this.encode, this.decode, this.size) = (encode, decode, size);

    public override byte[] GetBytes(T value) => encode(value);

    public override T Read(ref Buffer buffer)
    {
        int length = buffer.ReadInt();
        if (length < 0 || length > buffer.Length - buffer.Position || (size.HasValue && length != size))
            throw new InvalidDataException($"Invalid field length {length} for {typeof(T).Name}.");
        return decode(buffer.ReadBytes(length));
    }
}

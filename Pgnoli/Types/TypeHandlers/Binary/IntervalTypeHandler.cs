namespace Pgnoli.Types.TypeHandlers.Binary;

internal sealed class IntervalTypeHandler : BaseBinaryTypeHandler<TimeSpan>
{
    public override byte[] GetBytes(TimeSpan value) => IntervalCodec.Encode(PgInterval.FromTimeSpan(value));

    public override TimeSpan Read(ref Buffer buffer)
    {
        if (buffer.ReadInt() != 16)
            throw new InvalidOperationException();
        return IntervalCodec.Decode(buffer.ReadBytes(16)).ToTimeSpan();
    }
}

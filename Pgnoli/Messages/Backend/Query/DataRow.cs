using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.Messages.Backend.Query;

public sealed class DataRow : CodeMessage
{
    public const char Code = 'D';
    private readonly DataRowSerializer serializer;
    public DataRowPayload Payload { get; private set; }

    internal DataRow(DataRowSerializer serializer, DataRowPayload payload) : base(Code)
        => (this.serializer, Payload) = (serializer, payload);

    internal DataRow(ReadOnlySpan<byte> bytes, DataRowSerializer serializer) : base(Code, bytes)
        => this.serializer = serializer;

    internal DataRow(byte[] bytes, FieldDescription[] fields, TypeHandlerFactory factory)
        : this(bytes, new DataRowSerializer(fields, factory)) { }

    protected internal override void WritePayload(Buffer buffer)
        => serializer.WritePayload(Payload.Values, buffer);

    protected internal override void ReadPayload(Buffer buffer)
        => Payload = serializer.ReadPayload(buffer);

    public readonly record struct DataRowPayload(IReadOnlyList<object?> Values);

    public class DataRowBuilder : IMessageBuilder<DataRow>
    {
        private readonly DataRowSerializer serializer;
        private readonly List<object?> values = new();
        public DataRowPayload Payload => new(Array.AsReadOnly(values.ToArray()));

        public DataRowBuilder(FieldDescription[] fieldDescriptions, TypeHandlerFactory typeHandlerFactory)
            : this(new DataRowSerializer(fieldDescriptions, typeHandlerFactory)) { }

        public DataRowBuilder(DataRowSerializer serializer)
            => this.serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));

        public DataRowBuilder With(object? field)
        {
            values.Add(field);
            return this;
        }

        public DataRow Build() => serializer.Build(values.ToArray());
    }
}

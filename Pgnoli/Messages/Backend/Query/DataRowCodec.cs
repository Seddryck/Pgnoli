namespace Pgnoli.Messages.Backend.Query;

internal static class DataRowCodec
{
    internal static void Write(DataRow.DataRowPayload payload, Buffer buffer)
    {
        buffer.WriteShort((short)payload.Values.Count);
        for (int i = 0; i < payload.Values.Count; i++)
        {
            var writer = payload.TypeHandlerFactory.Instantiate(payload.FieldDescriptions[i]);
            writer.Write(payload.Values[i], ref buffer);
        }
    }

    internal static DataRow.DataRowPayload Read(Buffer buffer, DataRow.DataRowPayload payload)
    {
        var fieldCount = buffer.ReadShort();
        var values = new List<object>(fieldCount);
        for (int i = 0; i < fieldCount; i++)
        {
            var reader = payload.TypeHandlerFactory.Instantiate(payload.FieldDescriptions[i]);
            var value = reader.Read(ref buffer);
            values.Add(value);
        }
        return payload with { Values = values.AsReadOnly() };
    }
}

namespace Pgnoli.Messages.Frontend.Query;

internal static class QueryCodec
{
    internal static void Write(Query.QueryPayload payload, Buffer buffer)
    {
        buffer.WriteCString(payload.Sql);
    }

    internal static Query.QueryPayload Read(Buffer buffer)
    {
        var sql = buffer.ReadStringUntilNullTerminator();
        return new Query.QueryPayload(sql);
    }
}

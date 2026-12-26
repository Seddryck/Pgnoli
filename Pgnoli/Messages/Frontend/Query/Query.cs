using System;
using System.Reflection.Metadata;
using System.Text;


namespace Pgnoli.Messages.Frontend.Query
{
    public sealed class Query : CodeMessage
    {
        public const char Code = 'Q';

        public QueryPayload Payload { get; private set; }

        internal Query(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        internal Query(QueryPayload payload)
            : base(Code) { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
            => QueryCodec.Write(Payload, buffer);

        protected internal override void ReadPayload(Buffer buffer)
            => Payload = QueryCodec.Read(buffer);

        public static Query Create(string sql)
            => MessageSerializer.Build(new Query(new QueryPayload(sql)));

        public static QueryBuilder Message(string sql) => new(sql);

        public record struct QueryPayload(string Sql)
        { }

        public class QueryBuilder : IMessageBuilder<Query>
        {
            private QueryPayload Payload { get; set; }

            public QueryBuilder (string sql)
            {
                Payload = new QueryPayload(sql);
            }

            public Query Build() => Create(Payload.Sql);
        }
    }
}

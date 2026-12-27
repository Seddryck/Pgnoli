namespace Pgnoli.Messages.Frontend.Query
{
    public sealed class Parse : CodeMessage
    {
        public const char Code = 'P';

        public ParsePayload Payload { get; private set; }

        internal Parse(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        internal Parse(ParsePayload payload)
            : base(Code) { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteCString(Payload.Name);
            buffer.WriteCString(Payload.Sql);
            buffer.WriteUInt16(checked((ushort)Payload.ParameterCount));
            foreach (var type in Payload.ParameterTypes)
                buffer.WriteInt(type);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            var name = buffer.ReadStringUntilNullTerminator();
            var sql = buffer.ReadStringUntilNullTerminator();
            var count = buffer.ReadUInt16();
            var required = count * sizeof(int);
            if (required > buffer.Length - buffer.Position)
                throw new BufferOverflowException(buffer.Length, buffer.Position, required);

            var parameters = new int[count];
            for (int i = 0; i < count; i++)
                parameters[i] = buffer.ReadInt();
            Payload = new ParsePayload(name, sql, Array.AsReadOnly(parameters));
        }

        public static ParseBuilder Sql(string value) => new(value);

        public record struct ParsePayload(string Name, string Sql, IReadOnlyList<int> ParameterTypes)
        {
            public readonly int ParameterCount => ParameterTypes.Count;
        }

        public class ParseBuilder : IMessageBuilder<Parse>
        {
            private readonly List<int> parameters = new();
            private readonly string sql;
            private string name = string.Empty;

            internal ParseBuilder(string sql)
            {
                this.sql = sql;
            }

            public ParseBuilder Named(string name)
            {
                this.name = name;
                return this;
            }

            public ParseBuilder WithParameterType(int oid)
            {
                if (parameters.Count == ushort.MaxValue)
                    throw new InvalidOperationException("Parse supports at most 65,535 parameter type OIDs.");
                parameters.Add(oid);
                return this;
            }

            public Parse Build()
            {
                var msg = new Parse(new ParsePayload(name, sql, Array.AsReadOnly(parameters.ToArray())));
                msg.Write();
                return msg;
            }
        }
    }
}

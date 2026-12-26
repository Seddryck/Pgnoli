using Pgnoli.Types.TypeHandlers;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Messages.Backend.Query
{
    public sealed class DataRow : CodeMessage
    {
        public const char Code = 'D';
        public DataRowPayload Payload { get; private set; }

        internal DataRow(DataRowPayload payload)
            : base(Code) { (Payload) = (payload); }

        internal DataRow(byte[] bytes, FieldDescription[] fieldDescriptions, TypeHandlerFactory typeHandlerFactory)
            : base(Code, bytes) { Payload = new DataRowPayload(fieldDescriptions, typeHandlerFactory); }

        protected internal override void WritePayload(Buffer buffer)
            => DataRowCodec.Write(Payload, buffer);

        protected internal override void ReadPayload(Buffer buffer)
            => Payload = DataRowCodec.Read(buffer, Payload);

        public record struct DataRowPayload(IReadOnlyList<FieldDescription> FieldDescriptions, TypeHandlerFactory TypeHandlerFactory, IReadOnlyList<object> Values)
        {
            public DataRowPayload(FieldDescription[] fieldDescriptions, TypeHandlerFactory typeHandlerFactory)
                : this(Array.AsReadOnly(fieldDescriptions.ToArray()), typeHandlerFactory, Array.Empty<object>()) { }
        }

        public class DataRowBuilder : IMessageBuilder<DataRow>
        {
            private readonly DataRowPayload schema;
            private readonly List<object> values = new();
            public DataRowPayload Payload => schema with { Values = Array.AsReadOnly(values.ToArray()) };

            public DataRowBuilder(FieldDescription[] fieldDescriptions, TypeHandlerFactory typeHandlerFactory)
                => schema = new DataRowPayload(fieldDescriptions, typeHandlerFactory);

            public DataRowBuilder With(object field)
            {
                values.Add(field);
                return this;
            }

            public DataRow Build()
            {
                var msg = new DataRow(Payload);
                msg.Write();
                return msg;
            }
        }
    }
}

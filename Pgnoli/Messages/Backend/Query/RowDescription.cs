using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Pgnoli.Types;

namespace Pgnoli.Messages.Backend.Query
{
    /// <summary>Describes the ordered fields and wire formats used by subsequent result rows.</summary>
    public sealed class RowDescription : CodeMessage
    {
        public const char Code = 'T';

        public RowDescriptionPayload Payload { get; private set; }

        internal RowDescription(RowDescriptionPayload payload)
            : base(Code) { Payload = payload; }

        private readonly PgTypeRegistry registry = PgTypeRegistry.BuiltIns;

        internal RowDescription(ReadOnlySpan<byte> bytes, PgTypeRegistry? registry = null)
            : base(Code, bytes) { this.registry = registry ?? PgTypeRegistry.BuiltIns; }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteShort((short)Payload.Fields.Count);
            foreach (var field in Payload.Fields)
            {
                buffer.WriteString(field.Name);
                buffer.WriteByte(byte.MinValue);
                buffer.WriteInt(field.TableObjectId);
                buffer.WriteShort(field.ColumnAttributeNumber);
                buffer.WriteInt(field.PgType.DataTypeObjectId);
                buffer.WriteShort(field.PgType.DataTypeSize);
                buffer.WriteInt(field.PgType.TypeModifier);
                buffer.WriteShort((short)field.FormatCode);
            }
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            var fieldCount = buffer.ReadShort();
            var fields = new List<FieldDescription>();
            for (int i = 0; i < fieldCount; i++)
            {
                var field = new FieldDescription()
                {
                    Name = buffer.ReadStringUntilNullTerminator(),
                    TableObjectId = buffer.ReadInt(),
                    ColumnAttributeNumber = buffer.ReadShort(),
                    PgType = registry.ReadMetadata(buffer.ReadInt(), buffer.ReadShort(), buffer.ReadInt()),
                    FormatCode = (EncodingFormat)buffer.ReadShort(),
                };
                fields.Add(field);
            }
            Payload = new RowDescriptionPayload(fields.AsReadOnly());
        }

        /// <summary>Start a new schema using the built-in type mappings.</summary>
        public static RowDescriptionBuilder Message => new();
        /// <summary>Start a schema with application-defined mappings.</summary>
        /// <param name="registry">Use the same registry when creating row handlers.</param>
        /// <returns>A new schema builder.</returns>
        public static RowDescriptionBuilder Using(PgTypeRegistry registry) => new(registry);

        public record struct RowDescriptionPayload(IReadOnlyList<FieldDescription> Fields)
        {
            public RowDescriptionPayload()
                : this(Array.Empty<FieldDescription>()) { }
        }

        public class RowDescriptionBuilder : IMessageBuilder<RowDescription>
        {
            private readonly List<FieldDescription> fields = new();
            public RowDescriptionPayload Payload => new(Array.AsReadOnly(fields.ToArray()));
            private readonly FieldDescriptionFactory factory;

            internal RowDescriptionBuilder(PgTypeRegistry? registry = null)
                => factory = new FieldDescriptionFactory(registry);

            public RowDescriptionBuilder With(FieldDescription field)
            {
                fields.Add(field);
                return this;
            }

            public RowDescriptionBuilder With<T>(string name, EncodingFormat format)
                => With(typeof(T), name, format);

            public RowDescriptionBuilder With(Type type, string name, EncodingFormat format)
                => With(factory.Instantiate(type, name, format));

            public RowDescription Build()
            {
                var msg = new RowDescription(Payload);
                msg.Write();
                return msg;
            }
        }
    }
}

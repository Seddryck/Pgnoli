using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Reflection.Metadata;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Markup;
using System.Xml.Linq;
using static Pgnoli.Messages.Backend.Query.RowDescription;

namespace Pgnoli.Messages.Frontend.Query
{
    public sealed class Close : CodeMessage
    {
        public const char Code = 'C';

        public ClosePayload Payload { get; private set; }

        internal Close(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        internal Close(ClosePayload payload)
            : base(Code) { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteAsciiChar(Payload.PortalType == PortalType.PreparedStatement ? 'S' : 'P');
            buffer.WriteCString(Payload.Name);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            var portalType = buffer.ReadAsciiChar() == 'S' ? PortalType.PreparedStatement : PortalType.Portal;
            var name = buffer.ReadStringUntilNullTerminator();
            Payload = new ClosePayload(portalType, name);
        }

        public static Close Create(PortalType portalType, string name)
            => MessageSerializer.Build(new Close(new ClosePayload(portalType, name)));

        public static CloseBuilder PreparedStatement(string name) => new(PortalType.PreparedStatement, name);
        public static CloseBuilder UnnamedPreparedStatement => new(PortalType.PreparedStatement, string.Empty);
        public static CloseBuilder Portal(string name) => new(PortalType.Portal, name);
        public static CloseBuilder UnnamedPortal => new(PortalType.Portal, string.Empty);

        public record struct ClosePayload(PortalType PortalType, string Name)
        { }

        public class CloseBuilder : IMessageBuilder<Close>
        {
            private ClosePayload Payload { get; set; }

            internal CloseBuilder(PortalType value, string name)
            {
                Payload = Payload with { PortalType=value, Name = name };
            }

            public Close Build() => Create(Payload.PortalType, Payload.Name);
        }
    }

    public enum PortalType
    {
        PreparedStatement,
        Portal
    }
}

using Pgnoli.Messages.Frontend.Query;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Messages.Frontend.Handshake
{
    public sealed class SslRequest : Message
    {
        public SslRequestPayload Payload { get; private set; }

        internal SslRequest(ReadOnlySpan<byte> bytes)
            : base(bytes) { }

        internal SslRequest(SslRequestPayload payload)
            : base() { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteShort(Payload.StartRequestCode);
            buffer.WriteShort(Payload.EndRequestCode);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            var start = buffer.ReadShort();
            var end = buffer.ReadShort();
            Payload = new SslRequestPayload();
            if (start != Payload.StartRequestCode || end != Payload.EndRequestCode)
                throw new ArgumentException(nameof(buffer));
        }

        public static SslRequestBuilder Message => new();

        public record struct SslRequestPayload()
        {
            public short StartRequestCode { get; private set; } = 1234;
            public short EndRequestCode { get; private set; } = 5679;
        }

        public class SslRequestBuilder : IMessageBuilder<SslRequest>
        {
            private SslRequestPayload Payload { get; set; }

            internal SslRequestBuilder()
            {
                Payload = new SslRequestPayload();
            }

            public SslRequest Build()
            {
                var msg = new SslRequest(Payload);
                msg.Write();
                return msg;
            }
        }
    }
}

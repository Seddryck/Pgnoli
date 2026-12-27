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
        internal const int RequestCode = 80877103;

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

        public static SslRequest Create()
            => MessageSerializer.Build(new SslRequest(new SslRequestPayload()));

        public static SslRequestBuilder Message => new();

        public record struct SslRequestPayload()
        {
            public short StartRequestCode { get; private set; } = RequestCode >> 16;
            public short EndRequestCode { get; private set; } = RequestCode & 0xFFFF;
        }

        public class SslRequestBuilder : IMessageBuilder<SslRequest>
        {
            internal SslRequestBuilder() { }

            public SslRequest Build() => Create();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Messages.Backend.Handshake
{
    public sealed class ReadyForQuery : CodeMessage
    {
        private static readonly char[] ValidStates = new[] { 'I', 'T', 'E' };
        public const char Code = 'Z';

        internal ReadyForQueryPayload Payload { get; private set; }

        internal ReadyForQuery(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        internal ReadyForQuery(ReadyForQueryPayload payload)
            : base(Code) { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteAsciiChar(Payload.State);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            var state = buffer.ReadAsciiChar();
            if (!ValidStates.Contains(state))
                throw new ArgumentException(nameof(buffer));
            Payload = new ReadyForQueryPayload(state);
        }

        public static ReadyForQuery Create(char state)
        {
            if (!ValidStates.Contains(state))
                throw new ArgumentOutOfRangeException(nameof(state));
            return MessageSerializer.Build(new ReadyForQuery(new ReadyForQueryPayload(state)));
        }

        public static ReadyForQueryBuilder Idle => new ('I');
        public static ReadyForQueryBuilder TransactionBlock => new ('T');
        public static ReadyForQueryBuilder FailedTransactionBlock => new ('E');

        internal record struct ReadyForQueryPayload(char State) { }

        public class ReadyForQueryBuilder : IMessageBuilder<ReadyForQuery>
        {
            private ReadyForQueryPayload Payload { get; set; }

            internal ReadyForQueryBuilder (char state)
            {
                Payload = Payload with { State = state };
            }

            public ReadyForQuery Build() => Create(Payload.State);
        }
    }
}

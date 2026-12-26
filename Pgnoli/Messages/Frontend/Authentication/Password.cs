using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Messages.Frontend.Authentication
{
    public sealed class Password : CodeMessage
    {
        public const char Code = 'p';
        public PasswordPayload Payload { get; private set; }

        internal Password(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        internal Password(PasswordPayload payload)
            : base(Code) { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteString(Payload.Value);
            buffer.WriteByte(0);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            Payload = new PasswordPayload(buffer.ReadStringUntilNullTerminator());
        }

        public static Password Create(string password)
            => MessageSerializer.Build(new Password(new PasswordPayload(password)));

        public static PasswordBuilder Message(string password) => new(password);

        public record struct PasswordPayload(string Value) { }

        public class PasswordBuilder : IMessageBuilder<Password>
        {
            private PasswordPayload Payload { get; set; } = new();

            internal PasswordBuilder(string value)
            {
                Payload = Payload with { Value = value };
            }

            public Password Build() => Create(Payload.Value);
        }
    }
}

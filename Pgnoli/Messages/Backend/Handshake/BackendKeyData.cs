using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using static Pgnoli.Messages.Backend.Query.RowDescription;
using static Pgnoli.Messages.Backend.Authentication.Ok;

namespace Pgnoli.Messages.Backend.Handshake
{
    public class BackendKeyData : CodeMessage
    {
        public const char Code = 'K';
        public BackendKeyDataPayload Payload { get; private set; }

        public BackendKeyData(BackendKeyDataPayload payload)
            : base(Code) { Payload = payload; }

        public BackendKeyData(byte[] bytes)
            : base(Code, bytes) { }

        internal BackendKeyData(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteInt(Payload.ProcessId);
            Payload.Key.Write(buffer);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            Payload = new BackendKeyDataPayload(buffer.ReadInt(), 0) { Key = CancellationKey.Read(buffer) };
        }

        public static BackendKeyData Create(int processId, ReadOnlySpan<byte> secretKey)
            => MessageSerializer.Build(new BackendKeyData(new BackendKeyDataPayload(processId, 0) { Key = new(secretKey) }));

        public static BackendKeyData Create(int processId, int secretKey)
            => MessageSerializer.Build(new BackendKeyData(new BackendKeyDataPayload(processId, secretKey)));

        public static BackendKeyDataBuilder Message(int processId, int secretKey) => new(processId, secretKey);

        public record struct BackendKeyDataPayload(int ProcessId, int SecretKey)
        {
            internal CancellationKey Key { get; set; } = new(SecretKey);
            public int SecretKey
            {
                readonly get => Key.LegacyValue;
                set => Key = new(value);
            }
            public byte[] GetSecretKeyBytes() => Key.Bytes.ToArray();
            public override string ToString() => $"ProcessId = {ProcessId}, SecretKey = [redacted]";
        }

        public class BackendKeyDataBuilder : IMessageBuilder<BackendKeyData>
        {
            public BackendKeyDataPayload Payload { get; private set; }

            internal BackendKeyDataBuilder (int processId, int secretKey)
            {
                Payload = Payload with { ProcessId = processId, SecretKey = secretKey };
            }

            public BackendKeyData Build() => Create(Payload.ProcessId, Payload.SecretKey);
        }
    }
}

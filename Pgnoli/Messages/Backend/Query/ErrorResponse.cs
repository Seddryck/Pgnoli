using System.Collections.ObjectModel;

namespace Pgnoli.Messages.Backend.Query
{
    public sealed class ErrorResponse : CodeMessage
    {
        public const char Code = 'E';
        private static readonly Dictionary<string, ErrorSeverity> Severities =
            Enum.GetValues<ErrorSeverity>().ToDictionary(value => value.ToString(), StringComparer.OrdinalIgnoreCase);

        public ErrorResponsePayload Payload { get; private set; }

        internal ErrorResponse(ErrorResponsePayload payload)
            : base(Code) { Payload = payload; }

        internal ErrorResponse(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        protected internal override void WritePayload(Buffer buffer)
        {
            void WriteField(char key, string value)
            {
                buffer.WriteAsciiChar(key);
                buffer.WriteCString(value);
            }

            var severity = Enum.GetName(Payload.Severity)?.ToUpperInvariant()
                ?? throw new InvalidDataException("Unknown error severity.");
            WriteField('S', Payload.LocalizedSeverity ?? severity);
            if (Payload.OptionalMessages.ContainsKey('V'))
                WriteField('V', severity);
            WriteField('C', Payload.SqlState);
            WriteField('M', Payload.Message);
            foreach (var (key, value) in Payload.OptionalMessages)
                if (key != 'V')
                    WriteField(key, value);
            buffer.WriteByte(0);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            var options = new Dictionary<char, string>();
            string? displaySeverity = null;
            string sqlState = string.Empty, message = string.Empty;
            var key = buffer.ReadAsciiChar();
            while (key != '\0')
            {
                var value = buffer.ReadStringUntilNullTerminator();
                switch (key)
                {
                    case 'S': displaySeverity = value; break;
                    case 'C': sqlState = value; break;
                    case 'M': message = value; break;
                    default:
                        options.Add(key, value);
                        break;
                }
                key = buffer.ReadAsciiChar();
            }

            // S may be translated. V is the invariant spelling and can occur after S.
            var name = options.GetValueOrDefault('V') ?? displaySeverity;
            if (name == null || !Severities.TryGetValue(name, out var severity))
                throw new InvalidDataException("Missing or unknown error severity.");
            Payload = new ErrorResponsePayload(severity, sqlState, message, new ReadOnlyDictionary<char, string>(options))
            {
                LocalizedSeverity = displaySeverity != null && !Severities.ContainsKey(displaySeverity)
                    ? displaySeverity : null
            };
        }

        public static ErrorResponseBuilder Error(string sqlState, string message)
            => new(ErrorSeverity.Error, sqlState, message);

        public static ErrorResponseBuilder Fatal(string sqlState, string message)
            => new(ErrorSeverity.Fatal, sqlState, message);

        public static ErrorResponseBuilder Panic(string sqlState, string message)
            => new(ErrorSeverity.Panic, sqlState, message);

        public static ErrorResponseBuilder Warning(string sqlState, string message)
            => new(ErrorSeverity.Warning, sqlState, message);

        public static ErrorResponseBuilder Notice(string sqlState, string message)
           => new(ErrorSeverity.Notice, sqlState, message);

        public static ErrorResponseBuilder Debug(string sqlState, string message)
           => new(ErrorSeverity.Debug, sqlState, message);

        public static ErrorResponseBuilder Info(string sqlState, string message)
           => new(ErrorSeverity.Info, sqlState, message);

        public static ErrorResponseBuilder Log(string sqlState, string message)
           => new(ErrorSeverity.Log, sqlState, message);

        public record struct ErrorResponsePayload(ErrorSeverity Severity, string SqlState, string Message, IReadOnlyDictionary<char, string> OptionalMessages)
        {
            public string? LocalizedSeverity { get; internal init; } = null;
        }

        public class ErrorResponseBuilder : IMessageBuilder<ErrorResponse>
        {
            private readonly Dictionary<char, string> options = new();
            private readonly ErrorResponsePayload payload;

            public ErrorResponseBuilder(ErrorSeverity severity, string sqlState, string message)
                => payload = new ErrorResponsePayload(severity, sqlState, message, options);

            public ErrorResponseBuilder With(char key, string value)
            {
                options.Add(key, value);
                return this;
            }

            public ErrorResponse Build()
            {
                var msg = new ErrorResponse(payload with
                {
                    OptionalMessages = new ReadOnlyDictionary<char, string>(new Dictionary<char, string>(options))
                });
                msg.Write();
                return msg;
            }
        }
    }
}

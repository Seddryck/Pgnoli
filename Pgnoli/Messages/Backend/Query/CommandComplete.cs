using System.Globalization;

namespace Pgnoli.Messages.Backend.Query
{
    public sealed class CommandComplete : CodeMessage
    {
        public const char Code = 'C';

        public CommandCompletePayload Payload { get; private set; }

        internal CommandComplete(ReadOnlySpan<byte> bytes)
            : base(Code, bytes) { }

        internal CommandComplete(CommandCompletePayload payload)
            : base(Code) { Payload = payload; }

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteCString(Payload.Label);
        }

        protected internal override void ReadPayload(Buffer buffer)
            => Payload = ParseLabel(buffer.ReadStringUntilNullTerminator());

        private static bool RequiresCount(string tag)
            => tag is "INSERT" or "DELETE" or "UPDATE" or "MERGE" or "SELECT" or "MOVE" or "FETCH" or "COPY";

        // Only the old construction API needed a placeholder zero. An explicit wire count is always meaningful.
        private static ulong? SuppliedCount(string tag, ulong count)
            => count == 0 && !RequiresCount(tag) ? null : count;

        private static CommandCompletePayload ParseLabel(string label)
        {
            ArgumentNullException.ThrowIfNull(label);
            var split = label.LastIndexOf(' ');
            var tag = split < 0 ? label : label[..split];
            // Older Pgnoli releases also sent INSERT without its OID.
            if (tag.StartsWith("INSERT ", StringComparison.Ordinal))
            {
                if (!uint.TryParse(tag.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    throw new InvalidDataException("Invalid INSERT OID.");
                tag = "INSERT";
            }
            if (split >= 0 && ulong.TryParse(label.AsSpan(split + 1), NumberStyles.None,
                CultureInfo.InvariantCulture, out var count))
                return new CommandCompletePayload(tag, count);
            if (RequiresCount(tag))
                throw new InvalidDataException($"Missing or invalid row count for {tag}.");
            return new CommandCompletePayload(label, null);
        }

        /// <summary>Build a completion from a full command tag, for example BEGIN or CREATE TABLE.</summary>
        public static CommandComplete Create(string tag)
            => MessageSerializer.Build(new CommandComplete(ParseLabel(tag)));

        public static CommandComplete Create(string tag, int rowCount)
            => Create(tag, checked((ulong)rowCount));

        public static CommandComplete Create(string tag, ulong rowCount)
            => MessageSerializer.Build(new CommandComplete(new CommandCompletePayload(tag, SuppliedCount(tag, rowCount))));

        public static CommandCompleteBuilder Insert => new ("INSERT", 0);
        public static CommandCompleteBuilder Delete(int rowCount) => new("DELETE", rowCount);
        public static CommandCompleteBuilder Update(int rowCount) => new("UPDATE", rowCount);
        public static CommandCompleteBuilder Merge(int rowCount) => new("MERGE", rowCount);
        public static CommandCompleteBuilder Select(int rowCount) => new ("SELECT", rowCount);
        public static CommandCompleteBuilder Move(int rowCount) => new("MOVE", rowCount);
        public static CommandCompleteBuilder Fetch(int rowCount) => new("FETCH", rowCount);
        public static CommandCompleteBuilder Copy(int rowCount) => new("COPY", rowCount);

        public record struct CommandCompletePayload
        {
            public string Tag { get; set; }

            /// <summary>Null for a command without a count. Zero represents a reported count of zero.</summary>
            public ulong? AffectedRows { readonly get; private set; }

            /// <summary>Legacy count. Use AffectedRows for counts above Int32.MaxValue or absent counts.</summary>
            public int RowCount
            {
                readonly get => checked((int)(AffectedRows ?? 0));
                set => AffectedRows = SuppliedCount(Tag, checked((ulong)value));
            }

            public CommandCompletePayload(string Tag, int RowCount)
                : this(Tag, SuppliedCount(Tag, checked((ulong)RowCount))) { }

            internal CommandCompletePayload(string tag, ulong? count)
            {
                if (string.IsNullOrWhiteSpace(tag) || tag.Contains('\0'))
                    throw new ArgumentException("Expected a non-empty command tag without NUL.", nameof(tag));
                Tag = tag;
                AffectedRows = count;
            }

            public readonly void Deconstruct(out string Tag, out int RowCount)
                => (Tag, RowCount) = (this.Tag, this.RowCount);

            public readonly string Label => AffectedRows is not ulong count ? Tag
                : Tag == "INSERT" ? FormattableString.Invariant($"INSERT 0 {count}")
                : FormattableString.Invariant($"{Tag} {count}");

            public override readonly string ToString() => Label;
        }

        public class CommandCompleteBuilder : IMessageBuilder<CommandComplete>
        {
            public CommandCompletePayload Payload { get; private set; }

            internal CommandCompleteBuilder (string tag, int rowCount)
            {
                Payload = new CommandCompletePayload(tag, rowCount);
            }

            public CommandComplete Build() => Create(Payload.Tag, Payload.RowCount);
        }
    }
}

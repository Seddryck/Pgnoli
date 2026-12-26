using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Reflection.Metadata;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Markup;

namespace Pgnoli.Messages.Frontend.Query
{
    public sealed class Bind : CodeMessage
    {
        public const char Code = 'B';

        public BindPayload Payload { get; private set; }

        internal Bind(byte[] bytes)
            : base(Code, bytes) { }

        internal Bind(BindPayload payload)
            : base(Code) { Payload = payload; }

        protected override int GetPayloadLength()
            => Payload.Destination.Length + 1 + Payload.Source.Length + 1
                    + 2 * GetFormatValue() + 4
                    + 4 * Payload.Parameters.Count + Payload.Parameters.Sum(x => Math.Max(x.Length, 0))
                    + 2 + 2 * Payload.ResultsFormat.Length
               ;

        private int GetFormatValue()
            => Payload.Parameters.All(x => x.EncodingFormat == EncodingFormat.Text)
                ? 0
                : Payload.Parameters.All(x => x.EncodingFormat == EncodingFormat.Binary)
                    ? 1
                    : Payload.Parameters.Count;

        protected internal override void WritePayload(Buffer buffer)
        {
            buffer.WriteAsciiStringNullTerminator(Payload.Destination);
            buffer.WriteAsciiStringNullTerminator(Payload.Source);
            if (Payload.Parameters.All(x => x.EncodingFormat == EncodingFormat.Text))
                buffer.WriteShort(0);
            else if (Payload.Parameters.All(x => x.EncodingFormat == EncodingFormat.Binary))
            {
                buffer.WriteShort(1);
                buffer.WriteShort((short)EncodingFormat.Binary);
            }
            else
            {
                buffer.WriteShort((short)Payload.Parameters.Count);
                foreach (var parameter in Payload.Parameters)
                    buffer.WriteShort((short)parameter.EncodingFormat);
            }
            buffer.WriteShort((short)Payload.Parameters.Count);

            foreach (var parameter in Payload.Parameters)
            {
                buffer.WriteInt(parameter.Length);
                if (parameter.Value is { } value)
                    buffer.WriteBytes(value);
            }

            buffer.WriteShort((short)Payload.ResultsFormat.Length);
            foreach (var format in Payload.ResultsFormat.GetAll())
                buffer.WriteShort((short)format);
        }

        protected internal override void ReadPayload(Buffer buffer)
        {
            var destination = buffer.ReadStringUntilNullTerminator();
            var source = buffer.ReadStringUntilNullTerminator();
            // Parameter formats are followed by the parameter count and result format count.
            var formats = ReadFormats(buffer, trailingBytes: 2 * sizeof(short));
            var count = ReadCount(buffer, sizeof(int), trailingBytes: sizeof(short));
            if (formats.Length > 1 && formats.Length != count)
                throw new ArgumentException("Expected a format per parameter.");
            var parameters = new List<ParameterInfo>(count);
            for (int i = 0; i < count; i++)
            {
                var length = buffer.ReadInt();
                var format = formats.Length == 0 ? EncodingFormat.Text : formats[formats.Length == 1 ? 0 : i];
                parameters.Add(new ParameterInfo(format, length == -1 ? null : buffer.ReadBytes(length)));
            }

            Payload = new BindPayload(destination, source, parameters.AsReadOnly(), new ResultsFormat(ReadFormats(buffer)));
        }

        private static int ReadCount(Buffer buffer, int entrySize, int trailingBytes)
        {
            var count = (ushort)buffer.ReadShort();
            if (count * entrySize + trailingBytes > buffer.Length - buffer.Position)
                throw new InvalidDataException("Bind entry count exceeds the remaining payload.");
            return count;
        }

        private static EncodingFormat[] ReadFormats(Buffer buffer, int trailingBytes = 0)
        {
            var count = ReadCount(buffer, sizeof(short), trailingBytes);
            var formats = new EncodingFormat[count];
            for (int i = 0; i < formats.Length; i++)
                formats[i] = (EncodingFormat)buffer.ReadShort();
            return formats;
        }

        public static BindBuilder Portal(string destination, string source) => new (destination, source);
        public static BindBuilder UnnamedPortal => new();

        public record struct BindPayload(string Destination, string Source, IReadOnlyList<ParameterInfo> Parameters, IResultsFormat ResultsFormat);

        public interface IResultsFormat
        {
            EncodingFormat[] GetAll();
            int Length { get; }
        }

        private sealed class ResultsFormat : IResultsFormat
        {
            private readonly EncodingFormat[] formats;
            internal ResultsFormat(EncodingFormat[] formats) => this.formats = formats;
            public EncodingFormat[] GetAll() => formats.ToArray();
            public int Length => formats.Length;
        }

        public readonly record struct ParameterInfo
        {
            private readonly byte[]? value;
            public EncodingFormat EncodingFormat { get; }
            public byte[]? Value => value?.ToArray();
            internal int Length => value?.Length ?? -1;

            public ParameterInfo(EncodingFormat encodingFormat, byte[]? value)
                => (EncodingFormat, this.value) = (encodingFormat, value?.ToArray());
        }

        public class BindBuilder : IMessageBuilder<Bind>
        {
            private readonly string destination, source;
            private readonly List<ParameterInfo> parameters = new();
            private List<EncodingFormat>? results;
            private EncodingFormat defaultFormat;

            internal BindBuilder() : this(string.Empty, string.Empty) { }
            internal BindBuilder(string destination, string source)
                => (this.destination, this.source) = (destination, source);

            public BindBuilder WithParameter(EncodingFormat format, byte[]? value)
            {
                parameters.Add(new(format, value));
                return this;
            }

            public BindBuilder WithAllResultsAsText() => WithDefault(EncodingFormat.Text);
            public BindBuilder WithAllResultsAsBinary() => WithDefault(EncodingFormat.Binary);

            private BindBuilder WithDefault(EncodingFormat format)
            {
                defaultFormat = format;
                results = null;
                return this;
            }

            public BindBuilder WithResultFormat(EncodingFormat format)
            {
                (results ??= new()).Add(format);
                return this;
            }

            public Bind Build()
            {
                var msg = new Bind(new BindPayload(destination, source, Array.AsReadOnly(parameters.ToArray()),
                    new ResultsFormat(results?.ToArray() ?? new[] { defaultFormat })));
                msg.Write();
                return msg;
            }
        }
    }
}

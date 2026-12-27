using Pgnoli.Options.DateStyles;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Backend.Handshake;
using Commands = Pgnoli.Messages.Frontend.Query;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Types.TypeHandlers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Threading.Tasks;
using Pgnoli.Types.PgTypes;

namespace Pgnoli.Testing.Messages.Backend
{
    public class BackendParserTest
    {
        private class StubContext : IMessageContext
        {
            public FieldDescription[] FieldDescriptions => new[] { new FieldDescription("value", 0, 0, new Int(), EncodingFormat.Binary)};
            public TypeHandlerFactory TypeHandlerFactory => new (new IsoYMD());
        }

        [Test]
        public void RequiresContextAndInput()
        {
            Assert.Throws<ArgumentNullException>(() => new BackendParser(null!));
            var parser = new BackendParser(new StubContext());
            Assert.Throws<ArgumentNullException>(() => parser.Parse(null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => parser.Parse(Array.Empty<byte>(), 1, out _));
        }

        [TestCase("760000000C0003000000000000", 0x00030000)]
        [TestCase("760000001B00030002000000035F70712E7800C3A9005F70712E7800", 0x00030002, "_pq.x", "é", "_pq.x")]
        public void PreservesNegotiationVersionAndOptions(string hex, int version, params string[] names)
        {
            var frame = Convert.FromHexString(hex);
            var parser = new BackendParser(new StubContext());
            var reply = (NegotiateProtocolVersion)parser.Parse(frame);
            Assert.That(reply.Length, Is.EqualTo(frame.Length - 1));
            Assert.That(reply.Read(), Is.EqualTo(frame.Length));
            Assert.That(reply.Read(), Is.EqualTo(frame.Length));
            Assert.That(reply.Payload.SupportedVersion, Is.EqualTo(version));
            Assert.That(reply.Payload.UnrecognizedOptions, Is.EqualTo(names));
            Assert.That(MessageSerializer.Serialize(reply), Is.EqualTo(frame));

            var builder = NegotiateProtocolVersion.Message(version);
            foreach (var name in names)
                builder.WithOption(name);
            Assert.That(builder.Build().GetBytes(), Is.EqualTo(frame));
        }

        [TestCase("760000000800030000", typeof(BufferOverflowException))]
        [TestCase("760000000C00030000FFFFFFFF", typeof(InvalidDataException))]
        [TestCase("760000000C000300007FFFFFFF", typeof(InvalidDataException))]
        [TestCase("760000000E00030000000000027800", typeof(BufferOverflowException))]
        [TestCase("760000000D000300000000000178", typeof(BufferOverflowException))]
        [TestCase("760000000D000300000000000000", typeof(MessageNotFullyConsumedException))]
        public void RejectsMalformedNegotiation(string hex, Type error)
            => Assert.Throws(error, () => new BackendParser(new StubContext()).Parse(Convert.FromHexString(hex)));

        [TestCase("760000000E00030000000000017800")]
        [TestCase("520000000C00000005010203FF")]
        [TestCase("440000000E0001000000040000002A")]
        [TestCase("3200000004")]
        public void TryParseWaitsForEveryByteAndOwnsOnlyTheFirstFrame(string hex)
        {
            var parser = new BackendParser(new StubContext());
            var expected = Convert.FromHexString(hex);
            var input = Convert.FromHexString(hex + "3100000004");
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(parser.TryParse(input.AsSpan(0, i), out var partial, out var count), Is.False);
                Assert.That(partial, Is.Null);
                Assert.That(count, Is.Zero);
            }

            Assert.That(parser.TryParse(input, out var message, out var consumed), Is.True);
            Assert.That(consumed, Is.EqualTo(expected.Length));
            Assert.That(parser.Parse(input, consumed, out var length), Is.TypeOf<ParseComplete>());
            Assert.That(length, Is.EqualTo(5));
            Array.Clear(input);
            Assert.That(message!.GetBytes(), Is.EqualTo(expected));
            Assert.That(message.Read(), Is.EqualTo(consumed));
            Assert.That(MessageSerializer.Serialize(message), Is.EqualTo(expected));
        }

        [TestCase("3200000003", typeof(MessageUnexpectedLengthException))]
        [TestCase("327FFFFFFF", typeof(MessageUnexpectedLengthException))]
        [TestCase("320000000500", typeof(MessageNotFullyConsumedException))]
        [TestCase("52000000060000520000000800000000", typeof(BufferOverflowException))]
        [TestCase("FF00000004", typeof(MessageUnexpectedCodeException))]
        public void TryParseRejectsMalformedOrUnsupportedFrames(string hex, Type error)
        {
            var parser = new BackendParser(new StubContext());
            Assert.Throws(error, () => parser.TryParse(Convert.FromHexString(hex), out _, out _));
        }

        [Test]
        public void ReadsAuthenticationAndParameterFramesInSequence()
        {
            var parser = new BackendParser(new StubContext());
            var frames = new[]
            {
                ("520000000800000003", (Message)CleartextPassword.Create()),
                ("520000000C00000005010203FF", MD5Password.Create(new byte[] { 1, 2, 3, 255 })),
                ("520000000800000000", Ok.Create()),
                ("740000000E00020000001700000019", new ParameterDescription.ParameterDescriptionBuilder().With(23).With(25).Build()),
            };
            var remaining = Convert.FromHexString(string.Concat(frames.Select(frame => frame.Item1)));
            foreach (var (hex, built) in frames)
            {
                var expected = Convert.FromHexString(hex);
                Assert.That(built.GetBytes(), Is.EqualTo(expected));
                var result = parser.Parse(remaining);
                Assert.That(result, Is.TypeOf(built.GetType()));
                if (result is MD5Password md5)
                    Assert.That(md5.Payload.Salt, Is.EqualTo(expected[^4..]));
                Assert.That(result.Read(), Is.EqualTo(expected.Length));
                Assert.That(MessageSerializer.Serialize(result), Is.EqualTo(expected));
                remaining = remaining[result.Read()..];
            }
            Assert.That(remaining, Is.Empty);
        }

        [TestCase("", typeof(BufferEmptyException))]
        [TestCase("FF00000004", typeof(MessageUnexpectedCodeException))]
        [TestCase("450000001353343200433232303030004D780000", typeof(InvalidDataException))]
        [TestCase("45000000145342414400433232303030004D780000", typeof(InvalidDataException))]
        [TestCase("450000001B53464154414C005642414400433232303030004D780000", typeof(InvalidDataException))]
        [TestCase("430000000E53454C454354202D3100", typeof(InvalidDataException))]
        [TestCase("430000001E434F505920313834343637343430373337303935353136313600", typeof(InvalidDataException))]
        [TestCase("430000000B424547494E0000", typeof(MessageNotFullyConsumedException))]
        [TestCase("52000000080000000A", typeof(MessageUnexpectedCodeException))]
        [TestCase("520000", typeof(BufferOverflowException))]
        [TestCase("52000000080000", typeof(MessageUnexpectedLengthException))]
        [TestCase("52000000060000520000000800000000", typeof(BufferOverflowException))]
        [TestCase("520000000800000005", typeof(BufferOverflowException))]
        [TestCase("74000000060001", typeof(BufferOverflowException))]
        [TestCase("7400000006FFFF", typeof(BufferOverflowException))]
        [TestCase("740000000A000000000017", typeof(MessageNotFullyConsumedException))]
        public void RejectsInvalidFrames(string hex, Type error)
            => Assert.Throws(error, () => new BackendParser(new StubContext()).Parse(Convert.FromHexString(hex)));

        [TestCase("430000000A424547494E00", "BEGIN")]
        [TestCase("430000000B434F4D4D495400", "COMMIT")]
        [TestCase("4300000011435245415445205441424C4500", "CREATE TABLE")]
        [TestCase("430000000D53454C454354203000", "SELECT 0")]
        [TestCase("4300000014434F5059203231343734383336343800", "COPY 2147483648")]
        [TestCase("430000001E434F505920313834343637343430373337303935353136313500", "COPY 18446744073709551615")]
        public void CommandCompletePreservesTag(string hex, string label)
        {
            var bytes = Convert.FromHexString(hex);
            var result = (CommandComplete)new BackendParser(new StubContext()).Parse(bytes);
            Assert.That(result.Payload.Label, Is.EqualTo(label));
            Assert.That(result.Read(), Is.EqualTo(bytes.Length));
            Assert.That(MessageSerializer.Serialize(result), Is.EqualTo(bytes));
        }

        [TestCase("4500000016534552524F5200433232303030004D780000", ErrorSeverity.Error)]
        [TestCase("450000001653464154414C00433232303030004D780000", ErrorSeverity.Fatal)]
        [TestCase("45000000165350414E494300433232303030004D780000", ErrorSeverity.Panic)]
        public void StandardErrorSeverities(string hex, ErrorSeverity severity)
        {
            var bytes = Convert.FromHexString(hex);
            var result = (ErrorResponse)new BackendParser(new StubContext()).Parse(bytes);
            Assert.That(result.Payload.Severity, Is.EqualTo(severity));
            Assert.That(result.Payload.SqlState, Is.EqualTo("22000"));
            Assert.That(result.Payload.Message, Is.EqualTo("x"));
            Assert.That(result.Read(), Is.EqualTo(bytes.Length));
            Assert.That(MessageSerializer.Serialize(result), Is.EqualTo(bytes));
        }

        [TestCase("45000000265345525245555200564552524F5200433232303030004D78004464657461696C0000")]
        [TestCase("4500000026564552524F52005345525245555200433232303030004D78004464657461696C0000")]
        public void NonlocalizedSeverityWorksInEitherFieldOrder(string hex)
        {
            var result = (ErrorResponse)new BackendParser(new StubContext()).Parse(Convert.FromHexString(hex));
            Assert.That(result.Payload.Severity, Is.EqualTo(ErrorSeverity.Error));
            Assert.That(result.Payload.OptionalMessages['V'], Is.EqualTo("ERROR"));
            Assert.That(result.Payload.OptionalMessages['D'], Is.EqualTo("detail"));
            Assert.That(MessageSerializer.Serialize(result), Is.EqualTo(Convert.FromHexString(
                "45000000265345525245555200564552524F5200433232303030004D78004464657461696C0000")));
        }

        [TestCase("4900000004", typeof(EmptyQueryResponse))]
        [TestCase("6E00000004", typeof(NoData))]
        [TestCase("7300000004", typeof(PortalSuspended))]
        public void QueryResponseHasNoPayload(string hex, Type type)
        {
            var bytes = Convert.FromHexString(hex);
            var parser = new BackendParser(new StubContext());
            var result = parser.Parse(bytes);
            Assert.That(result, Is.TypeOf(type));
            Assert.That(result.Length, Is.EqualTo(4));
            Assert.That(result.Read(), Is.EqualTo(5));
            Assert.That(MessageSerializer.Serialize(result), Is.EqualTo(bytes));
            var extra = Convert.FromHexString(hex[..2] + "0000000500");
            Assert.Throws<MessageNotFullyConsumedException>(() => parser.Parse(extra));
        }

        [Test]
        public void EmptySimpleQueryReturnsReadyWithoutCommandComplete()
        {
            var query = Commands.Query.Create(string.Empty);
            Assert.That(query.GetBytes(), Is.EqualTo(Convert.FromHexString("510000000500")));
            Assert.That(EmptyQueryResponse.Message.Build().GetBytes(), Is.EqualTo(Convert.FromHexString("4900000004")));
            AssertResponses("49000000045A0000000549", typeof(EmptyQueryResponse), typeof(ReadyForQuery));
        }

        [Test]
        public void DescribeStatementWithoutResultColumns()
        {
            Assert.That(NoData.Message.Build().GetBytes(), Is.EqualTo(Convert.FromHexString("6E00000004")));
            AssertResponses("3100000004740000000600006E00000004", typeof(ParseComplete), typeof(ParameterDescription), typeof(NoData));
        }

        [Test]
        public void LimitedExecuteSuspendsThenResumesPortal()
        {
            var parser = new Pgnoli.Messages.Frontend.FrontendParser();
            var bytes = Convert.FromHexString("450000000A7000000000014800000004450000000A7000000000005300000004");
            var first = (Commands.Execute)parser.Parse(bytes, 0, out var offset);
            Assert.That(first.Payload.MaxRowCount, Is.EqualTo(1));
            Assert.That(parser.Parse(bytes, offset, out var flushed), Is.TypeOf<Commands.Flush>());
            offset += flushed;
            Assert.That(PortalSuspended.Message.Build().GetBytes(), Is.EqualTo(Convert.FromHexString("7300000004")));
            AssertResponses("440000000E000100000004000000017300000004", typeof(DataRow), typeof(PortalSuspended));

            var next = (Commands.Execute)parser.Parse(bytes, offset, out var executed);
            Assert.That(next.Payload.Name, Is.EqualTo(first.Payload.Name));
            Assert.That(next.Payload.MaxRowCount, Is.Zero);
            Assert.That(parser.Parse(bytes, offset + executed, out _), Is.TypeOf<Commands.Sync>());
            AssertResponses("430000000D53454C4543542031005A0000000549", typeof(CommandComplete), typeof(ReadyForQuery));
        }

        private static void AssertResponses(string hex, params Type[] types)
        {
            var remaining = Convert.FromHexString(hex);
            var parser = new BackendParser(new StubContext());
            foreach (var type in types)
            {
                var response = parser.Parse(remaining);
                Assert.That(response, Is.TypeOf(type));
                remaining = remaining[response.Read()..];
            }
            Assert.That(remaining, Is.Empty);
        }

        private sealed class MutableDateStyle : IDateStyle
        {
            public string DateSeparator => "/";
            public string DateFormat { get; set; } = "MM/dd/yyyy";
            public string TimeFormat => "HH:mm:ss";
            public string TimestampFormat => $"{DateFormat} {TimeFormat}";
            public string TimestampTzFormat => $"{TimestampFormat}zzz";
        }

        private sealed class DateContext : IMessageContext
        {
            public FieldDescription[] FieldDescriptions { get; } = new[] { FieldDescription.Date("day", EncodingFormat.Text) };
            public TypeHandlerFactory TypeHandlerFactory { get; }

            public DateContext(IDateStyle style) => TypeHandlerFactory = new TypeHandlerFactory(style);
        }

        [Test]
        public void RebuildsHandlersWhenTheSameDateStyleChanges()
        {
            var style = new MutableDateStyle();
            var parser = new BackendParser(new DateContext(style));
            // One text column containing 02/03/2024.
            var bytes = Convert.FromHexString("440000001400010000000A30322F30332F32303234");
            var first = (DataRow)parser.Parse(bytes);
            style.DateFormat = "dd/MM/yyyy";
            var second = (DataRow)parser.Parse(bytes);
            Assert.That(first.Payload.Values.Single(), Is.EqualTo(new DateOnly(2024, 2, 3)));
            Assert.That(second.Payload.Values.Single(), Is.EqualTo(new DateOnly(2024, 3, 2)));
        }

        [Test]
        [TestCase("Backend.Query.BindComplete.Default", typeof(BindComplete))]
        [TestCase("Backend.Query.CloseComplete.Default", typeof(CloseComplete))]
        [TestCase("Backend.Query.CommandComplete.SelectRowCount", typeof(CommandComplete))]
        [TestCase("Backend.Query.DataRow.SingleInt", typeof(DataRow))]
        [TestCase("Backend.Query.ErrorResponse.Default", typeof(ErrorResponse))]
        [TestCase("Backend.Query.ParseComplete.Default", typeof(ParseComplete))]
        [TestCase("Backend.Query.RowDescription.SingleInt", typeof(RowDescription))]
        public void Parse(string msgPath, Type expected) 
        {
            var reader = new ResourceBytesReader();
            var bytes = reader.Read(msgPath);
            
            var parser = new BackendParser(new StubContext());
            var msg = parser.Parse(bytes);
            Assert.That(msg, Is.TypeOf(expected));
        }
    }
}

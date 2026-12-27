using Pgnoli.Options.DateStyles;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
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
        [TestCase("52000000080000000A", typeof(MessageUnexpectedCodeException))]
        [TestCase("520000", typeof(BufferOverflowException))]
        [TestCase("52000000080000", typeof(MessageUnexpectedLengthException))]
        [TestCase("52000000060000520000000800000000", typeof(BufferOverflowException))]
        [TestCase("520000000800000005", typeof(BufferOverflowException))]
        [TestCase("74000000060001", typeof(BufferOverflowException))]
        public void RejectsInvalidFrames(string hex, Type error)
            => Assert.Throws(error, () => new BackendParser(new StubContext()).Parse(Convert.FromHexString(hex)));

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

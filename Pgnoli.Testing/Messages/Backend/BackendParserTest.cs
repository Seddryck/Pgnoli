using Pgnoli.Options.DateStyles;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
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

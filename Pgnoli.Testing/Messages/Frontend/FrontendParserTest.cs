using Pgnoli.Options.DateStyles;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Types.TypeHandlers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Testing.Messages.Frontend
{
    public class FrontendParserTest
    {
        [Test]
        public void ReadsSslAndStartupByRequestCode()
        {
            var parser = new FrontendParser();
            var bytes = Convert.FromHexString("0000000804D2162F0000001B0003000175736572007500646174616261736500640000");
            Assert.That(SslRequest.Create().GetBytes(), Is.EqualTo(bytes[..8]));
            var ssl = parser.Parse(bytes, 0, out var length);
            Assert.That(ssl, Is.TypeOf<SslRequest>());
            Assert.That(length, Is.EqualTo(8));
            Assert.That(MessageSerializer.Serialize(ssl), Is.EqualTo(bytes[..8]));
            var startup = (Startup)parser.Parse(bytes, length, out var consumed);
            Assert.That(consumed, Is.EqualTo(27));
            Assert.That(startup.Payload.Major, Is.EqualTo(3));
            Assert.That(startup.Payload.Minor, Is.EqualTo(1));
            Assert.That(startup.Payload.Options["user"], Is.EqualTo("u"));
            Assert.That(MessageSerializer.Serialize(startup), Is.EqualTo(bytes[8..]));
        }

        [TestCase("0000000804D21631", typeof(MessageUnexpectedCodeException))]
        [TestCase("000000090004000000", typeof(MessageUnexpectedCodeException))]
        [TestCase("0000000904D2162F00", typeof(MessageNotFullyConsumedException))]
        [TestCase("0000000800030000", typeof(BufferOverflowException))]
        [TestCase("00000007000300", typeof(BufferOverflowException))]
        public void RejectsInvalidInitialFrames(string hex, Type error)
            => Assert.Throws(error, () => new FrontendParser().TryParse(Convert.FromHexString(hex), out _, out _));

        [Test]
        [TestCase("Frontend.Query.Bind.UnnamedPortal", typeof(Bind))]
        [TestCase("Frontend.Query.Close.UnnamedPortal", typeof(Close))]
        [TestCase("Frontend.Query.Describe.UnnamedPortal", typeof(Describe))]
        [TestCase("Frontend.Query.Execute.UnnamedPortal", typeof(Execute))]
        [TestCase("Frontend.Query.Query.To_timestamp", typeof(Pgnoli.Messages.Frontend.Query.Query))]
        [TestCase("Frontend.Query.Parse.To_timestamp", typeof(Parse))]
        [TestCase("Frontend.Query.Sync.Default", typeof(Sync))]
        public void Parse(string msgPath, Type expected) 
        {
            var reader = new ResourceBytesReader();
            var bytes = reader.Read(msgPath);
            
            var parser = new FrontendParser();
            var msg = parser.Parse(bytes, 0, out var length);
            Assert.That(msg, Is.TypeOf(expected));
            Assert.That(length, Is.EqualTo(bytes.Length));
        }
    }
}

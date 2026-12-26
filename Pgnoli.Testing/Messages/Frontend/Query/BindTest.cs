using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Pgnoli.Messages.Frontend.Query;

namespace Pgnoli.Testing.Messages.Frontend.Query
{
    public class BindTest
    {
        [TestCase("420000000C0000000100000000")] // Parameter format with no room for both following counts
        [TestCase("420000000C0000000000010000")] // Parameter with no length
        [TestCase("420000000C0000000000000001")] // Result format with no code
        public void RejectsCountsThatCannotFitInTheFrame(string hex)
        {
            var bytes = Convert.FromHexString(hex);
            Assert.Throws<InvalidDataException>(() => new Bind(bytes).Read());
        }

        [Test]
        public void ReadsSharedBinaryFormatAndFullLengthBeforeResultCodes()
        {
            var bytes = Convert.FromHexString("42000000180000000100010001000000040000002A00010000");
            var bind = new Bind(bytes);
            Assert.That(bind.Read(), Is.EqualTo(bytes.Length));
            Assert.That(bind.Payload.Parameters.Single().EncodingFormat, Is.EqualTo(Pgnoli.Messages.EncodingFormat.Binary));
            Assert.That(bind.Payload.Parameters.Single().Value, Is.EqualTo(new byte[] { 0, 0, 0, 42 }));
            Assert.That(bind.Payload.ResultsFormat.GetAll(), Is.EqualTo(new[] { Pgnoli.Messages.EncodingFormat.Text }));
        }

        [Test]
        public void Write_Default_Success()
        {
            var msg = Bind.UnnamedPortal.WithAllResultsAsBinary().Build();
            var bytes = msg.GetBytes();

            var reader = new ResourceBytesReader();
            Assert.That(bytes, Is.EqualTo(reader.Read("Frontend.Query.Bind.UnnamedPortal")));
        }

        [Test]
        public void Read_UnnamedPortal_Success()
        {
            var reader = new ResourceBytesReader();
            var bytes = reader.Read("Frontend.Query.Bind.UnnamedPortal");
            var msg = new Bind(bytes);

            Assert.DoesNotThrow(() => msg.Read());
        }
    }
}

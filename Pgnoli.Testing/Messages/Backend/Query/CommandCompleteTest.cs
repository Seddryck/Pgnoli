using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Pgnoli.Messages.Backend.Query;

namespace Pgnoli.Testing.Messages.Backend.Query
{
    public class CommandCompleteTest
    {
        [Test]
        public void ExplicitZeroInCustomCommandTagIsPreserved()
        {
            var bytes = Convert.FromHexString("430000000D435553544F4D203000");
            var message = new CommandComplete(bytes);
            message.Read();
            Assert.That(message.Payload.AffectedRows, Is.EqualTo(0UL));
            Assert.That(Pgnoli.Messages.MessageSerializer.Serialize(message), Is.EqualTo(bytes));
        }

        private static CommandComplete.CommandCompleteBuilder[] BuilderCases
            => new[]
            {
                CommandComplete.Select(1978),
                CommandComplete.Delete(1978),
                CommandComplete.Merge(1978),
                CommandComplete.Move(1978),
                CommandComplete.Update(1978),
                CommandComplete.Fetch(1978),
                CommandComplete.Copy(1978),
            };

        [Test]
        [TestCaseSource(nameof(BuilderCases))]
        public void Roundtrip_SelectRowCount_Success(CommandComplete.CommandCompleteBuilder builder)
        {
            var msg = builder.Build();
            Assert.That(msg.Payload.RowCount, Is.EqualTo(1978));

            var bytes = msg.GetBytes();
            Assert.That(bytes, Is.Not.Null);
            Assert.That(bytes, Has.Length.GreaterThan(0));
            Assert.That(bytes[0], Is.EqualTo('C'));

            var roundtrip = new CommandComplete(bytes);
            Assert.DoesNotThrow(() => roundtrip.Read());
            Assert.Multiple(() =>
            {
                Assert.That(msg.Payload.Tag, Is.EqualTo(roundtrip.Payload.Tag));
                Assert.That(msg.Payload.RowCount, Is.EqualTo(roundtrip.Payload.RowCount));
            });
        }

        [Test]
        public void Roundtrip_InsertZeroRows_Success()
        {
            var msg = CommandComplete.Insert.Build();
            Assert.That(msg.Payload.RowCount, Is.EqualTo(0));
            Assert.That(msg.Payload.Label, Is.EqualTo("INSERT 0 0"));

            var bytes = msg.GetBytes();
            Assert.That(bytes, Is.Not.Null);
            Assert.That(bytes, Has.Length.GreaterThan(0));
            Assert.That(bytes[0], Is.GreaterThanOrEqualTo('A').And.LessThanOrEqualTo('Z'));

            var roundtrip = new CommandComplete(bytes);
            Assert.DoesNotThrow(() => roundtrip.Read());
            Assert.Multiple(() =>
            {
                Assert.That(msg.Payload.Tag, Is.EqualTo(roundtrip.Payload.Tag));
                Assert.That(msg.Payload.RowCount, Is.EqualTo(roundtrip.Payload.RowCount));
            });
        }

        [Test]
        public void InsertUsesOidAndRowCount()
        {
            var bytes = Convert.FromHexString("430000000F494E534552542030203100");
            var message = CommandComplete.Create("INSERT", 1);
            Assert.That(message.GetBytes(), Is.EqualTo(bytes));

            var decoded = new CommandComplete(bytes);
            Assert.That(decoded.Read(), Is.EqualTo(bytes.Length));
            Assert.That(decoded.Payload.Tag, Is.EqualTo("INSERT"));
            Assert.That(decoded.Payload.RowCount, Is.EqualTo(1));
        }

        [Test]
        public void ReadsLegacyTwoTokenInsert()
        {
            var message = new CommandComplete(Convert.FromHexString("430000000D494E53455254203100"));
            message.Read();
            Assert.That(message.Payload.RowCount, Is.EqualTo(1));
            Assert.That(message.Payload.Label, Is.EqualTo("INSERT 0 1"));
        }

        [Test]
        public void Write_SelectRowCount_Success()
        {
            var msg = CommandComplete.Select(1).Build();
            var bytes = msg.GetBytes();

            var reader = new ResourceBytesReader();
            Assert.That(bytes, Is.EqualTo(reader.Read("Backend.Query.CommandComplete.SelectRowCount")));
        }

        [Test]
        public void Read_SelectRowCount_Success()
        {
            var reader = new ResourceBytesReader();
            var bytes = reader.Read("Backend.Query.CommandComplete.SelectRowCount");
            var msg = new CommandComplete(bytes);

            Assert.DoesNotThrow(() => msg.Read());
            Assert.That(msg.Payload.Tag, Is.EqualTo("SELECT"));
            Assert.That(msg.Payload.RowCount, Is.EqualTo(1));
        }
    }
}

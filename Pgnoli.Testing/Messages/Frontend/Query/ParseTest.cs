using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Pgnoli.Messages.Frontend.Query;
using Pgnoli.Messages;
using Pgnoli.Messages.Frontend;
using System.Buffers.Binary;

namespace Pgnoli.Testing.Messages.Frontend.Query
{
    public class ParseTest
    {
        [TestCase(0)]
        [TestCase(32767)]
        [TestCase(32768)]
        [TestCase(65535)]
        public void ReadsAndWritesUnsignedTypeCount(int count)
        {
            // P, length, empty statement name and SQL, count, then OIDs.
            var frame = new byte[9 + (sizeof(int) * count)];
            frame[0] = (byte)'P';
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(1), frame.Length - 1);
            BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(7), (ushort)count);
            var builder = Parse.Sql("");
            for (int i = 0; i < count; i++)
            {
                BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(9 + (sizeof(int) * i)), i);
                builder.WithParameterType(i);
            }
            Assert.That(builder.Build().GetBytes().AsSpan().SequenceEqual(frame), Is.True);

            var parser = new FrontendParser();
            var message = (Parse)parser.Parse(frame, 0, out var consumed);
            Assert.That(consumed, Is.EqualTo(frame.Length));
            Assert.That(message.Payload.ParameterCount, Is.EqualTo(count));
            Assert.That(message.Payload.ParameterTypes.SequenceEqual(Enumerable.Range(0, count)), Is.True);
            Assert.That(message.Read(), Is.EqualTo(frame.Length));
            Assert.That(MessageSerializer.Serialize(message).AsSpan().SequenceEqual(frame), Is.True);
        }

        [TestCase("50000000080000FFFF", typeof(BufferOverflowException))]
        [TestCase("500000000B00000001000000", typeof(BufferOverflowException))]
        [TestCase("500000000C0000000000000017", typeof(MessageNotFullyConsumedException))]
        public void RejectsMismatchedTypeCount(string hex, Type error)
            => Assert.Throws(error, () => new FrontendParser().Parse(Convert.FromHexString(hex), 0, out _));

        [Test]
        public void IncompletePrefixesAndFollowingSync()
        {
            var input = Convert.FromHexString("500000000C00000001000000175300000004");
            var parser = new FrontendParser();
            for (var i = 0; i < 13; i++)
            {
                Assert.That(parser.TryParse(input.AsSpan(0, i), out var partial, out var consumed), Is.False);
                Assert.That(partial, Is.Null);
                Assert.That(consumed, Is.Zero);
            }
            Assert.That(parser.TryParse(input, out var message, out var size), Is.True);
            Assert.That(((Parse)message!).Payload.ParameterTypes, Is.EqualTo(new[] { 23 }));
            Assert.That(size, Is.EqualTo(13));
            Assert.That(parser.Parse(input, size, out _), Is.TypeOf<Sync>());
        }

        [Test]
        public void Write_To_timestamp_Success()
        {
            var msg = Parse.Sql("select to_timestamp('2022-12-10 15:18:16+7', 'YYYY-MM-DD HH24:MI:SSTZH')::timestamptz").Build();
            var bytes = msg.GetBytes();

            var reader = new ResourceBytesReader();
            Assert.That(bytes, Is.EqualTo(reader.Read("Frontend.Query.Parse.To_timestamp")));
        }

        [Test]
        public void Read_To_timestamp_Success()
        {
            var reader = new ResourceBytesReader();
            var bytes = reader.Read("Frontend.Query.Parse.To_timestamp");
            var msg = new Parse(bytes);

            Assert.DoesNotThrow(() => msg.Read());
        }
    }
}

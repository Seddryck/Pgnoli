using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using static Pgnoli.Messages.Backend.Query.FieldDescription;

namespace Pgnoli.Testing.Messages.Backend.Query
{
    public class RowDescriptionTest
    {
        [Test]
        public void CharacterAndTemporalMetadataMatchesWire()
        {
            var schema = RowDescription.Message
                .With(BpChar("c", EncodingFormat.Text))
                .With(TimeTz("t", EncodingFormat.Binary))
                .With(TimestampTz("s", EncodingFormat.Text))
                .With<Guid>("u", EncodingFormat.Binary).Build();
            var bytes = Convert.FromHexString("54000000560004" +
                "630000000000000000000412FFFF000000050000" +
                "7400000000000000000004F2000CFFFFFFFF0001" +
                "7300000000000000000004A00008FFFFFFFF0000" +
                "750000000000000000000B860010FFFFFFFF0001");
            Assert.That(schema.GetBytes(), Is.EqualTo(bytes));
            var parsed = new RowDescription(bytes);
            parsed.Read();
            Assert.That(parsed.Payload.Fields, Is.EqualTo(schema.Payload.Fields));
        }

        [Test]
        public void Roundtrip_Ok_Success()
        {
            var msg = new RowDescription.RowDescriptionBuilder()
                            .With<string>("Facet", EncodingFormat.Text)
                            .With<DateTime>("Instant", EncodingFormat.Binary)
                            .With<decimal>("Measurement", EncodingFormat.Text)
                            .Build();
            var bytes = msg.GetBytes();
            Assert.That(bytes, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(bytes, Has.Length.GreaterThan(0));
                Assert.That(bytes[0], Is.GreaterThanOrEqualTo('A').And.LessThanOrEqualTo('Z'));
            });

            var roundtrip = new RowDescription(bytes);
            Assert.DoesNotThrow(() => roundtrip.Read());
            Assert.Multiple(() =>
            {
                Assert.That(roundtrip.Payload!.Fields, Has.Count.EqualTo(msg.Payload!.Fields.Count));
                foreach (var field in roundtrip.Payload!.Fields)
                {
                    Assert.That(msg.Payload!.Fields.Any(x => field.Name == x.Name));
                    var msgField = msg.Payload!.Fields.Single(x => field.Name == x.Name);
                    Assert.Multiple(() =>
                    {
                        Assert.That(field.TableObjectId, Is.EqualTo(msgField.TableObjectId));
                        Assert.That(field.ColumnAttributeNumber, Is.EqualTo(msgField.ColumnAttributeNumber));
                        Assert.That(field.PgType.DataTypeObjectId, Is.EqualTo(msgField.PgType.DataTypeObjectId));
                        Assert.That(field.PgType.DataTypeSize, Is.EqualTo(msgField.PgType.DataTypeSize));
                        Assert.That(field.PgType.TypeModifier, Is.EqualTo(msgField.PgType.TypeModifier));
                        Assert.That(field.FormatCode, Is.EqualTo(msgField.FormatCode));
                    });
                }
            });
        }
    }
}
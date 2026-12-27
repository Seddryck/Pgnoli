using NUnit.Framework;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;

namespace Pgnoli.ConsumerTests;

public class BackendParserTest
{
    private sealed class Context : IMessageContext
    {
        public FieldDescription[] FieldDescriptions { get; set; } = Array.Empty<FieldDescription>();
        public TypeHandlerFactory TypeHandlerFactory { get; } = new(new DateStyleFactory().Instantiate("ISO, YMD"));
    }

    [Test]
    public void CallerSuppliesTheSchemaForEachResult()
    {
        var context = new Context();
        var parser = new BackendParser(context);
        // One binary int4 column named x, followed by a row containing 42.
        var input = Convert.FromHexString(
            "540000001A00017800000000000000000000170004FFFFFFFF0001" +
            "440000000E0001000000040000002A");

        Assert.That(parser.TryParse(input, out var message, out var consumed), Is.True);
        Assert.That(consumed, Is.EqualTo(27));
        var description = (RowDescription)message!;
        Assert.That(description.Payload.Fields.Single().Name, Is.EqualTo("x"));
        Assert.That(context.FieldDescriptions, Is.Empty);
        Assert.Throws<ArgumentException>(() => parser.Parse(input, consumed, out _));

        context.FieldDescriptions = description.Payload.Fields.ToArray();
        var row = (DataRow)parser.Parse(input, consumed, out var length);
        Assert.That(length, Is.EqualTo(15));
        Assert.That(row.Payload.Values.Single(), Is.EqualTo(42));

        context.FieldDescriptions = Array.Empty<FieldDescription>();
        var empty = (DataRow)parser.Parse(Convert.FromHexString("44000000060000"));
        Assert.That(empty.Payload.Values, Is.Empty);
    }
}

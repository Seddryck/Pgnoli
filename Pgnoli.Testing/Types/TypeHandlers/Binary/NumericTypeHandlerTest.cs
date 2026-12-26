using Pgnoli.Types.TypeHandlers.Binary;

namespace Pgnoli.Testing.Types.TypeHandlers.Binary
{
    public class NumericTypeHandlerTest
    {
        private static byte[] StringToBytes(string value)
            => value.Split("-").Select(byte.Parse).ToArray();

        private static byte[] IntToBytes(int value)
            => BitConverter.GetBytes(value).Reverse().ToArray();

        private static readonly TestCaseData[] Cases =
        {
            new(0m, "0-0-0-0-0-0-0-3"),
            new(1m, "0-1-0-0-0-0-0-3-0-1"),
            new(-1m, "0-1-0-0-64-0-0-3-0-1"),
            new(0.001m, "0-1-255-255-0-0-0-3-0-10"),
            new(0.123m, "0-1-255-255-0-0-0-3-4-206"),
            new(0.1m, "0-1-255-255-0-0-0-3-3-232"),
            new(1.1m, "0-2-0-0-0-0-0-3-0-1-3-232"),
            new(10002m, "0-2-0-1-0-0-0-3-0-1-0-2"),
            new(10002.1m, "0-3-0-1-0-0-0-3-0-1-0-2-3-232"),
            new(10_000_000_000_000_001m, "0-5-0-4-0-0-0-3-0-1-0-0-0-0-0-0-0-1"),
        };

        [TestCaseSource(nameof(Cases))]
        public void Write_Binary_Success(decimal value, string expected)
        {
            var handler = new DecimalTypeHandler();
            var bytes = StringToBytes(expected);
            var buffer = new Buffer();
            buffer.Allocate(4 + bytes.Length);
            handler.Write(value, ref buffer);

            Assert.That(buffer.GetBytes()[..4], Is.EqualTo(IntToBytes(bytes.Length)));
            Assert.That(buffer.GetBytes()[4..], Is.EqualTo(bytes));
        }

        // PostgreSQL may omit groups of zeroes at either end of the number.
        private static readonly TestCaseData[] SparseCases =
        {
            new(10_000m, "0-1-0-1-0-0-0-0-0-1"),
            new(-0.00001234m, "0-1-255-254-64-0-0-8-4-210"),
        };

        [TestCaseSource(nameof(Cases))]
        [TestCaseSource(nameof(SparseCases))]
        public void Read_Binary_Success(decimal expected, string value)
        {
            var bytes = StringToBytes(value);
            var buffer = new Buffer(IntToBytes(bytes.Length).Concat(bytes).ToArray());

            var handler = new DecimalTypeHandler();
            var result = handler.Read(ref buffer);

            Assert.That(buffer.IsEnd(), Is.True);
            Assert.That(result, Is.EqualTo(expected));
        }
    }
}

using Pgnoli.Types.TypeHandlers.Text;

namespace Pgnoli.Testing.Types.TypeHandlers.Text
{
    public class DecimalTypeHandlerTest
    {
        private static byte[] StringToBytes(string value)
            => value.Split("-").Select(byte.Parse).ToArray();

        private static byte[] IntToBytes(int value)
            => BitConverter.GetBytes(value).Reverse().ToArray();

        private static readonly TestCaseData[] Cases =
        {
            new(0m, "48"),
            new(1m, "49"),
            new(0.1m, "48-46-49"),
            new(-0.1m, "45-48-46-49"),
        };

        [TestCaseSource(nameof(Cases))]
        public void Write_Text_Success(decimal value, string expected)
        {
            var handler = new DecimalTypeHandler();
            var bytes = StringToBytes(expected);
            var buffer = new Buffer();
            buffer.Allocate(4 + bytes.Length);
            handler.Write(value, ref buffer);

            Assert.That(buffer.GetBytes()[..4], Is.EqualTo(IntToBytes(bytes.Length)));
            Assert.That(buffer.GetBytes()[4..], Is.EqualTo(bytes));
        }

        [TestCaseSource(nameof(Cases))]
        public void Read_Text_Success(decimal expected, string value)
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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Types.TypeHandlers.Binary
{
    internal class DecimalTypeHandler : BaseBinaryTypeHandler<decimal>
    {
        const short SignPositive = 0;
        const short SignNegative = 64 * 256;

        public override byte[] GetBytes(decimal value)
        {
            var str = Math.Abs(value).ToString(CultureInfo.InvariantCulture.NumberFormat);
            var tokens = str.Split('.');
            var integerStr = tokens[0] == "0" ? string.Empty : tokens[0];
            var decimalStr = tokens.Length == 2 ? tokens[1] : string.Empty;

            var array = new List<short>();
            var integerChunks = Chunk(string.Concat(integerStr.Reverse()), 4).Reverse().ToArray();
            foreach (var chunk in integerChunks)
                array.Add(Convert.ToInt16(string.Concat(chunk.Reverse())));

            var decimalChunks = Chunk(decimalStr, 4).ToArray();
            foreach (var chunk in decimalChunks)
                array.Add(Convert.ToInt16(chunk.PadRight(4, '0')));

            // PostgreSQL omits outer zero groups but retains the original fractional scale.
            var first = array.FindIndex(digit => digit != 0);
            var count = first < 0 ? 0 : array.FindLastIndex(digit => digit != 0) - first + 1;
            var weight = count == 0 ? 0 : integerChunks.Length - 1 - first;
            var buffer = new Buffer(new byte[8 + (count * sizeof(short))]);

            buffer.WriteShort((short)count);
            buffer.WriteShort((short)weight);
            buffer.WriteShort(value >= 0 ? SignPositive : SignNegative);
            buffer.WriteShort((short)decimalStr.Length);

            for (var i = 0; i < count; i++)
                buffer.WriteShort(array[first + i]);

            return buffer.GetBytes();
        }

        public override decimal Read(ref Buffer buffer)
        {
            var size = buffer.ReadInt();
            var capacity = buffer.ReadShort();
            if (size != 8 + capacity * 2)
                throw new ArgumentOutOfRangeException();

            var weight = buffer.ReadShort();
            var sign = buffer.ReadShort() == SignPositive ? 1 : -1;
            var scale = buffer.ReadShort();

            // PostgreSQL stores base-10000 digits starting at the given weight.
            // Keep each place value in decimal so no binary rounding enters the result.
            const decimal radix = 10_000m;
            var place = 1m;
            for (int i = 0; i < weight; i++)
                place *= radix;
            for (int i = 0; i > weight && place != 0; i--)
                place /= radix;

            var value = 0m;
            for (int i = 0; i < capacity; i++)
            {
                value += buffer.ReadShort() * place;
                place /= radix;
            }

            return Math.Round(value * sign, scale);
        }

        private IEnumerable<string> Chunk(string str, int chunkSize)
        {
            for (int i = 0; i < str.Length; i += chunkSize)
            {
                var subStr = str.Substring(i, Math.Min(chunkSize, str.Length - i));
                yield return subStr;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Types.TypeHandlers.Binary
{
    internal class IntervalTypeHandler : BaseBinaryTypeHandler<TimeSpan>
    {
        protected LongTypeHandler MillisecondsHandler { get; set; }
        protected IntTypeHandler DaysHandler { get; set; }

        public IntervalTypeHandler()
            => (MillisecondsHandler, DaysHandler) = (new(), new());

        public override byte[] GetBytes(TimeSpan value)
        {
            var bytes = new byte[16];
            MillisecondsHandler.GetBytes((value.Ticks - TimeSpan.TicksPerDay * value.Days) / 10).CopyTo(bytes, 0);
            DaysHandler.GetBytes(value.Days).CopyTo(bytes, 8);
            return bytes;
        }

        public override TimeSpan Read(ref Buffer buffer)
        {
            if (buffer.ReadInt() != 16)
                throw new InvalidOperationException();
            var ticks = checked(ReadUnderlyingValue<long>(ref buffer) * 10);
            var days = buffer.ReadInt();
            if (buffer.ReadInt() != 0)
                throw new InvalidCastException("Calendar months have no fixed TimeSpan duration.");
            return TimeSpan.FromDays(days).Add(new TimeSpan(ticks));
        }
    }
}

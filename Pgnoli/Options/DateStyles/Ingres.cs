using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace Pgnoli.Options.DateStyles
{
    internal abstract class Ingres : IDateStyle
    {
        public string DateSeparator => "/";
        public abstract string DateFormat { get; }
        public string TimestampFormat => $"{DateFormat} HH:mm:ss.FF";
        public string TimestampTzFormat => $"{DateFormat} {TimeFormat} UTC";
        public string TimeFormat => $"HH:mm:ss.ff";
    }
}

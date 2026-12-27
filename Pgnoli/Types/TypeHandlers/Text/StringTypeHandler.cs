using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Types.TypeHandlers.Text
{
    internal class StringTypeHandler : BaseTextTypeHandler<string>
    {
        private readonly Func<string, string>? validate;

        public StringTypeHandler(Func<string, string>? validate = null)
            => this.validate = validate;

        protected override string Convert(string value)
            => validate?.Invoke(value) ?? value;
        protected override string Parse(string value)
            => value;
    }
}

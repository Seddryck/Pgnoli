using Pgnoli.Types.TypeHandlers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Types.TypeHandlers.Text
{
    internal abstract class BaseTextTypeHandler<T> : BaseTypeHandler<T>, ITypeReader<T>, ITypeWriter<T>
    {
        private readonly Encoding encoding;

        protected BaseTextTypeHandler(Encoding? encoding = null)
            => this.encoding = encoding ?? Encoding.UTF8;

        public override T Read(ref Buffer buffer)
        {
            var size = buffer.ReadInt();
            var bytes = buffer.ReadBytes(size);
            return Parse(encoding.GetString(bytes));
        }

        protected abstract T Parse(string value);

        public override void Write(T value, ref Buffer buffer)
        {
            var str = Convert(value);
            buffer.WriteInt(encoding.GetByteCount(str));
            buffer.WriteString(str);
        }

        protected abstract string Convert(T value);
    }
}

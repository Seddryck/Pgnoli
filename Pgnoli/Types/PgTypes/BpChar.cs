using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Pgnoli.Types.PgTypes
{
    internal class BpChar : PgType
    {
        // PostgreSQL stores the declared character count plus VARHDRSZ.
        internal const int SingleCharacter = 4 + 1;

        public BpChar()
            : base(1042, -1, SingleCharacter) { }
    }
}

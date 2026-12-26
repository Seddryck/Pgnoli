using Pgnoli.Types;
using Pgnoli.Types.PgTypes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using static Pgnoli.Messages.Backend.Query.FieldDescription;

namespace Pgnoli.Messages.Backend.Query
{
    public record struct FieldDescription(
        string Name,
        int TableObjectId,
        short ColumnAttributeNumber,
        PgType PgType,
        EncodingFormat FormatCode
   )
    {
        /// <summary>
        /// Return the length of this field 
        /// </summary>
        /// <remarks>
        /// 4 (int tableObjectId) + 2 (short columnAttributeNumber) + 4 (int dataTypeObjectId) + 2 (short dataTypeSize) + 4 (int typeModifier) + 2 (short formatCode)
        /// 4 + 2 + 4 + 2 + 4 + 2 = 18
        /// Add name length, plus 1 for null terminator '\0'
        /// </remarks>
        public readonly int Length
            => 18 + Encoding.UTF8.GetByteCount(Name) + 1;

        public static FieldDescription Varchar(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(string)), format);

        public static FieldDescription BpChar(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(char)), format);

        public static FieldDescription Bool(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(bool)), format);

        public static FieldDescription Smallint(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(short)), format);

        public static FieldDescription Int(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(int)), format);

        public static FieldDescription Bigint(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(long)), format);

        public static FieldDescription Real(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(float)), format);

        public static FieldDescription Float(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(double)), format);

        public static FieldDescription Numeric(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(decimal)), format);

        public static FieldDescription Date(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(DateOnly)), format);

        public static FieldDescription Time(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(TimeOnly)), format);

        public static FieldDescription TimeTz(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetTypeByOid(1266), format);

        public static FieldDescription Timestamp(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(DateTime)), format);

        public static FieldDescription TimestampTz(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(DateTimeOffset)), format);

        public static FieldDescription Interval(string name, EncodingFormat format)
            => new(name, 0, 0, PgTypeRegistry.BuiltIns.GetDefault(typeof(TimeSpan)), format);
    }
}

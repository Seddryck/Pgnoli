# Choose a type and field format

Start with the [type matrix](types-matrix.md) for your package. A PostgreSQL
object identifier (OID) selects the logical type. The field description also
carries the declared type size, modifier and requested wire format. A size of
-1 denotes variable width. A modifier conveys type-specific information such
as a length constraint. Neither replaces a value's length prefix.

`RowDescription.Message.With<int>` asks the registry for the CLR default,
[int4, OID 23](types-matrix.md#oid-23). `With(FieldDescription)` keeps the
explicit OID. `TypeHandlerFactory.Instantiate(field)` selects the registered
handler by **OID and format** and passes through the modifier for bit strings. The schema supplies each field OID. Binary arrays also carry the element OID in their payload.

## Arrays

Choose an explicit field such as [int4[]](types-matrix.md#oid-1007) with
`new FieldDescription("items", 0, 0, registry.GetTypeByOid(1007), EncodingFormat.Binary)`.
The array OID 1007 selects the handler. Its element OID 23 selects int4.
Use `EncodingFormat.Text` for the same values in PostgreSQL array syntax.

For example, `new PgArray(23, new[] { 2, 2 }, new object?[] { 1, null, -2, 3 }, new[] { -1, 1 })`
represents `[-1:0][1:2]={{1,NULL},{-2,3}}`. Values follow row-major order,
with the last index varying fastest. Supply up to six positive lengths,
one lower bound per dimension (default 1), and exactly the corresponding
number of values. Use `new PgArray(23, Array.Empty<int>(), Array.Empty<object>())`
for `{}` and pass `null` to the row for SQL NULL.

`PgArray` has no CLR default. For example, [text arrays](types-matrix.md#oid-1009)
use element OID 25 and [varchar arrays](types-matrix.md#oid-1015) use 1043.
Both use CLR strings. The handler quotes and escapes text elements, keeping
`"NULL"`, `""` and an unquoted `NULL` distinct. A CLR `byte[]` remains a
single bytea value. Each element uses the corresponding scalar handler and
inherits its supported formats and limitations.

## Choose a family

* For [boolean](types-matrix.md#oid-16) use text t or f or the binary representation.
  Pick [int2](types-matrix.md#oid-21), [int4](types-matrix.md#oid-23) or
  [int8](types-matrix.md#oid-20) according to signed range.
* [float4](types-matrix.md#oid-700) and [float8](types-matrix.md#oid-701)
  represent approximate values. Check the CLR range and precision of
  [numeric, OID 1700](types-matrix.md#oid-1700) before sending exact decimals.
  Binary fields carry the scale of the supplied `decimal`. For example,
  `1.23456m` has scale 5 and `0.0001m` has scale 4. Earlier writers always
  sent scale 3, which could cause readers to round those values.
* A string defaults to [varchar](types-matrix.md#oid-1043).
  For [text](types-matrix.md#oid-25) construct an explicit field using
  `handlers.Registry.GetTypeByOid(25)`. The current `BpChar` helper describes
  [internal char, OID 18](types-matrix.md#oid-18). Do not advertise padded
  character data as OID 18. PostgreSQL bpchar is 1042.
* Use [name](types-matrix.md#oid-19) explicitly for identifiers up to 63 UTF-8
  bytes. [bytea](types-matrix.md#oid-17) maps to `byte[]`. Its text writer uses
  `\x` hex and the reader also accepts PostgreSQL escape syntax.
* [uuid](types-matrix.md#oid-2950) maps to `Guid`. Its binary form uses network
  byte order. The text form uses the standard hyphenated representation.
* Wrap document strings in [PgJson](types-matrix.md#oid-114),
  [PgJsonb](types-matrix.md#oid-3802) or [PgXml](types-matrix.md#oid-142).
  Each retains the original text. XML accepts fragments and prohibits DTDs.
* [PgBit](types-matrix.md#oid-1560) and [PgVarbit](types-matrix.md#oid-1562)
  take strings of zeros and ones. A nonnegative modifier sets the exact length
  for bit or the maximum length for varbit.
* Use [PgInet](types-matrix.md#oid-869) for a host and prefix or
  [PgCidr](types-matrix.md#oid-650) for a network with zero host bits.
  [PgMacaddr](types-matrix.md#oid-829) and [PgMacaddr8](types-matrix.md#oid-774)
  take a `PhysicalAddress` of six or eight bytes respectively.
* [date](types-matrix.md#oid-1082), [time](types-matrix.md#oid-1083) and
  [timestamp](types-matrix.md#oid-1114) carry no time zone. Match the session's
  DateStyle for text. For example, changing from ISO to German changes how a
  date is printed. Binary date fields use a fixed representation.
* `DateTimeOffset` defaults to [timestamptz](types-matrix.md#oid-1184).
  Use `FieldDescription.TimeTz("at", EncodingFormat.Binary)` for
  [timetz](types-matrix.md#oid-1266). Its handler restores a time and offset
  with 2000-01-01 as a placeholder date. It cannot preserve a calendar date.
  Text requires an explicit offset such as `+05:30`.
* An explicit [interval](types-matrix.md#oid-1186) OID or a schema read from
  the wire selects `PgInterval(Months, Days, Microseconds)`. For a fixed
  duration, declare `With<TimeSpan>` or use `FieldDescription.Interval`.
  Both text and binary conversions to `TimeSpan` reject calendar months.
  Interval text uses `IntervalStyle=postgres`. Neither interval nor timetz
  depends on DateStyle.

See the [built-in field formats](design.md#built-in-field-formats) for
explicit OIDs, modifiers and input restrictions.

## Encode and read a mixed row

Use the [console project](quickstart.md) for this extended-query result.
The client requests binary for id, text for both strings.

{{sample:imports mixed-formats}}

Expect `44000000160003000000040000002A00000000FFFFFFFF` and `42 / '' / NULL`.
After D and length 22, the two-byte count is three. Each signed Int32 length
counts only the following field bytes. Four bytes carry binary 42. A zero
length is an empty string. A length of -1 is SQL NULL and bypasses the handler.

See <xref:Pgnoli.Types.PgTypeRegistry>, <xref:Pgnoli.Messages.Backend.Query.RowDescription>
and <xref:Pgnoli.Messages.Backend.Query.DataRowSerializer> for signatures.

Reuse the serializer for the same ordered fields, formats, registry and
DateStyle. Create another when any of those change. Send the matching
[RowDescription](messages.md#backend-rowdescription) first. See the
[batch example](tutorials.md#returning-result-sets) and
[registration rules](design.md#type-registration). Try a [custom binary handler](extensions.md#a-private-binary-type).

## Preserve calendar months in a binary row

Run this as a separate program in the same console project.

{{sample:imports type-imports binary-fields}}

The first line prints the frame as hex. The UUID starts with `00112233`,
the JSONB field contains `01 7B 7D` (version 1 and `{}`), and the interval
stores -1 microsecond, 1 day and 2 months in that wire order. The second
line prints `2`. Keeping those components separate avoids guessing how
many days a calendar month represents.

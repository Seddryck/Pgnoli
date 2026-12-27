# Working with data

Answer just sent 42 as text. The client received two bytes, `34 32`,
the UTF8 characters 4 and 2. A client asking for a binary integer receives
`00 00 00 2A` instead. Both represent the same C# `int`.

## PostgreSQL and .NET types

Look at `With<int>("n", EncodingFormat.Text)` in [Answer](results.md).
It makes two choices. The CLR type selects a PostgreSQL type through the
registry. The format tells the client how to read the bytes.

| C# value | Default PostgreSQL type | Object identifier (OID) |
| --- | --- | --- |
| `42` | int4 | 23 |
| `"answer"` | varchar | 1043 |
| `true` | bool | 16 |

Several PostgreSQL types can share a CLR type. If a client expects `text`
(OID 25), supply an explicit field from the registry instead of relying
on the string default.

## Text and binary formats

The simple query path sends text. In [the parameter example](queries.md),
the client can request binary output while sending its parameter as text.
Use `active.Fields` to honour the format selected at Bind.

## Type handlers

A type handler reads or writes one non-null value. The row serializer
takes care of the length and NULL marker. To see the boundary, try the
[mixed row](#encode-and-read-a-mixed-row) below.

## Arrays

Choose an explicit field such as `int4[]` with
`new FieldDescription("items", 0, 0, registry.GetTypeByOid(1007), EncodingFormat.Binary)`.
The array OID 1007 selects the handler. Its element OID 23 selects int4.
Use `EncodingFormat.Text` for the same values in PostgreSQL array syntax.

For example, `new PgArray(23, new[] { 2, 2 }, new object?[] { 1, null, -2, 3 }, new[] { -1, 1 })`
represents `[-1:0][1:2]={{1,NULL},{-2,3}}`. Values follow row-major order,
with the last index varying fastest. Supply up to six positive lengths,
one lower bound per dimension (default 1), and exactly the corresponding
number of values. Use `new PgArray(23, Array.Empty<int>(), Array.Empty<object>())`
for `{}` and pass `null` to the row for SQL NULL.

`PgArray` has no CLR default. For example, `text arrays`
use element OID 25 and `varchar arrays` use 1043.
Both use CLR strings. The handler quotes and escapes text elements, keeping
`"NULL"`, `""` and an unquoted `NULL` distinct. A CLR `byte[]` remains a
single bytea value. Each element uses the corresponding scalar handler and
inherits its supported formats and limitations.

## Choose a family

* For `boolean` use text t or f or the binary representation.
  Pick `int2`, `int4` or
  `int8` according to signed range.
* `float4` and `float8`
  represent approximate values. Check the CLR range and precision of
  `numeric, OID 1700` before sending exact decimals.
  Binary fields carry the scale of the supplied `decimal`. For example,
  `1.23456m` has scale 5 and `0.0001m` has scale 4. Earlier writers always
  sent scale 3, which could cause readers to round those values.
* A string defaults to `varchar`.
  For `text` construct an explicit field using
  `handlers.Registry.GetTypeByOid(25)`.
* `char` and `FieldDescription.BpChar` default to `character(1)` (OID 1042,
  modifier 5). Other `bpchar` widths use `string` and preserve trailing spaces.
  For PostgreSQL's one-byte internal `"char"`, select OID 18 explicitly
  and use a `char` with a value between 0 and 255.
* Use `name` explicitly for identifiers up to 63 UTF-8
  bytes. `bytea` maps to `byte[]`. Its text writer uses
  `\x` hex and the reader also accepts PostgreSQL escape syntax.
* `uuid` maps to `Guid`. Its binary form uses network
  byte order. The text form uses the standard hyphenated representation.
* Wrap document strings in `PgJson`,
  `PgJsonb` or `PgXml`.
  Each retains the original text. XML accepts fragments and prohibits DTDs.
* `PgBit` and `PgVarbit`
  take strings of zeros and ones. A nonnegative modifier sets the exact length
  for bit or the maximum length for varbit.
* Use `PgInet` for a host and prefix or
  `PgCidr` for a network with zero host bits.
  `PgMacaddr` and `PgMacaddr8`
  take a `PhysicalAddress` of six or eight bytes respectively.
* `date`, `time` and
  `timestamp` carry no time zone. Match the session's
  DateStyle for text. For example, changing from ISO to German changes how a
  date is printed. Binary date fields use a fixed representation.
* `DateTimeOffset` defaults to `timestamptz`.
  Use `FieldDescription.TimeTz("at", EncodingFormat.Binary)` for
  `timetz`. Its handler restores a time and offset
  with 2000-01-01 as a placeholder date. It cannot preserve a calendar date.
  Text requires an explicit offset such as `+05:30`.
* An explicit `interval` OID or a schema read from
  the wire selects `PgInterval(Months, Days, Microseconds)`. For a fixed
  duration, declare `With<TimeSpan>` or use `FieldDescription.Interval`.
  Both text and binary conversions to `TimeSpan` reject calendar months.
  Interval text uses `IntervalStyle=postgres`. Neither interval nor timetz
  depends on DateStyle.

See the [built-in field formats](design.md#built-in-field-formats) for
explicit OIDs, modifiers and input restrictions.

## Encode and read a mixed row

Use a separate [console project](quickstart.md) for this extended-query result.
The client requests binary for id, text for both strings.

{{sample:imports mixed-formats}}

Expect `44000000160003000000040000002A00000000FFFFFFFF` and `42 / '' / NULL`.
After D and length 22, the two-byte count is three. Each signed Int32 length
counts only the following field bytes. Four bytes carry binary 42. A zero
length is an empty string. A length of -1 is SQL NULL and bypasses the handler.

Reuse the serializer for the same ordered fields, formats, registry and
DateStyle. Create another when any of those change. Send the matching
`RowDescription` first. See the
[batch example](results.md) and
[registration rules](design.md#type-registration). Try a [custom binary handler](extensions.md#a-private-binary-type).

## Preserve calendar months in a binary row

Run this as a separate program in the same console project.

{{sample:imports type-imports binary-fields}}

The first line prints the frame as hex. The UUID starts with `00112233`,
the JSONB field contains `01 7B 7D` (version 1 and `{}`), and the interval
stores -1 microsecond, 1 day and 2 months in that wire order. The second
line prints `2`. Keeping those components separate avoids guessing how
many days a calendar month represents.


## Custom types

Try [a product code with value 42](extensions.md#a-private-binary-type)
to see how a private OID selects a handler.

Next, [inspect the messages carrying these values](concepts.md).

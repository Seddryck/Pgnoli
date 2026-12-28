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

## Money and object identifiers

Use `PgMoney` for [money (790)](types-matrix.md#oid-790). Its `MinorUnits`
property holds the signed 64-bit integer sent in network byte order.
PostgreSQL's `lc_monetary` determines the scale and display conventions.
Binary preserves the raw count even when the scale differs between servers.
Check the scale before interpreting or transferring an amount.

Text reads and writes use the canonical C locale form, such as `-$1,234.56`
for `new PgMoney(-123456)`. The dollar sign, comma grouping and two decimal
places are required. Other currency formats are rejected. The handler never
consults the machine culture or the server locale. Use binary for other
locales. A CLR `decimal` still selects `numeric`.

A `uint` selects [oid (26)](types-matrix.md#oid-26). The following aliases
require an explicit field. All use four unsigned big-endian bytes in binary
and accept only ASCII decimal digits from 0 through 4294967295 in text.

| Identifier type | OID |
| --- | ---: |
| [regproc](types-matrix.md#oid-24) | 24 |
| [regprocedure](types-matrix.md#oid-2202) | 2202 |
| [regoper](types-matrix.md#oid-2203) | 2203 |
| [regoperator](types-matrix.md#oid-2204) | 2204 |
| [regclass](types-matrix.md#oid-2205) | 2205 |
| [regtype](types-matrix.md#oid-2206) | 2206 |
| [regconfig](types-matrix.md#oid-3734) | 3734 |
| [regdictionary](types-matrix.md#oid-3769) | 3769 |
| [regnamespace](types-matrix.md#oid-4089) | 4089 |
| [regrole](types-matrix.md#oid-4096) | 4096 |
| [regcollation](types-matrix.md#oid-4191) | 4191 |

PostgreSQL may return a name like `public.orders`, a signature like
`abs(integer)` or a placeholder like `-`. These raise `FormatException`.
Pgnoli never queries a catalog. Request binary or cast to `oid` in SQL
to receive the number. Cast to `text` to retain the server's spelling.

This row sends `$1.23`, the maximum OID, a numeric `regclass` and a quantity.

{{sample:imports type-imports money-identifiers}}

## Choose a family

What would change if Answer returned something besides an integer and a label?

| If you need to return… | Start here |
| --- | --- |
| A fixed-width label or an identifier | [Character types and encoding](characters.md) |
| A price or a measurement | [Numeric precision](numeric.md) |
| A timestamp or a duration | [Dates, times and intervals](temporal.md) |
| Several values in one column | [Arrays and dimensions](arrays.md) |

Use text `t` or `f` or the binary representation for `boolean`.
For arbitrary bytes use `bytea` with a CLR `byte[]`. Its text writer uses
`\x` hex and the reader also accepts PostgreSQL escape syntax.

* `uuid` maps to `Guid`. Its binary form uses network
  byte order. The text form uses the standard hyphenated representation.
* Wrap document strings in `PgJson`,
  `PgJsonb` or `PgXml`.
  Each retains the original text. XML accepts fragments and prohibits DTDs.
* Use `new PgJsonPath("$.items[*]")` for a [jsonpath expression (OID 4072)](types-matrix.md#oid-4072).
  Select the column with `.With<PgJsonPath>("path", format)`. The wrapper
  preserves the expression in `Value` and rejects null, blank text and embedded
  NUL. PostgreSQL handles syntax checking and evaluation. Pass `null` to the row
  for SQL NULL. Text uses UTF-8. Binary prefixes the same bytes with version 1
  and rejects a missing or unsupported version. For the root expression `$`,
  the complete fields are `0000000124` (text) and `000000020124` (binary).
* `PgBit` and `PgVarbit`
  take strings of zeros and ones. A nonnegative modifier sets the exact length
  for bit or the maximum length for varbit.
* Use `PgInet` for a host and prefix or
  `PgCidr` for a network with zero host bits.
  `PgMacaddr` and `PgMacaddr8`
  take a `PhysicalAddress` of six or eight bytes respectively.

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

## Arrays of characters, geometric values and ranges

Select the array OID with `registry.GetTypeByOid` for text or binary fields.
Pass the element OID to `PgArray`. For example, an `int4range[]` field uses
OID 3905, its array contains elements of OID 3904, and each `PgRange`
uses subtype OID 23. See [array syntax and dimensions](arrays.md).

| Array type and OID | Element OID | CLR element |
| --- | --- | --- |
| [bpchar[] (1014)](types-matrix.md#oid-1014) | 1042 | `char` or `string` |
| [point[] (1017)](types-matrix.md#oid-1017) | 600 | `PgPoint` |
| [lseg[] (1018)](types-matrix.md#oid-1018) | 601 | `PgLineSegment` |
| [path[] (1019)](types-matrix.md#oid-1019) | 602 | `PgPath` |
| [box[] (1020)](types-matrix.md#oid-1020) | 603 | `PgBox` |
| [polygon[] (1027)](types-matrix.md#oid-1027) | 604 | `PgPolygon` |
| [line[] (629)](types-matrix.md#oid-629) | 628 | `PgLine` |
| [circle[] (719)](types-matrix.md#oid-719) | 718 | `PgCircle` |
| [int4range[] (3905)](types-matrix.md#oid-3905) | 3904 | `PgRange` |
| [numrange[] (3907)](types-matrix.md#oid-3907) | 3906 | `PgRange` |
| [tsrange[] (3909)](types-matrix.md#oid-3909) | 3908 | `PgRange` |
| [tstzrange[] (3911)](types-matrix.md#oid-3911) | 3910 | `PgRange` |
| [daterange[] (3913)](types-matrix.md#oid-3913) | 3912 | `PgRange` |
| [int8range[] (3927)](types-matrix.md#oid-3927) | 3926 | `PgRange` |
| [int4multirange[] (6150)](types-matrix.md#oid-6150) | 4451 | `PgMultirange` |
| [nummultirange[] (6151)](types-matrix.md#oid-6151) | 4532 | `PgMultirange` |
| [tsmultirange[] (6152)](types-matrix.md#oid-6152) | 4533 | `PgMultirange` |
| [tstzmultirange[] (6153)](types-matrix.md#oid-6153) | 4534 | `PgMultirange` |
| [datemultirange[] (6155)](types-matrix.md#oid-6155) | 4535 | `PgMultirange` |
| [int8multirange[] (6157)](types-matrix.md#oid-6157) | 4536 | `PgMultirange` |

## Ranges and multiranges

Select the field explicitly with `registry.GetTypeByOid(3904)` for int4range,
for example. Both formats use the subtype handler. The first argument to
`new PgRange(23, 1, 5)` is the subtype OID. This represents `[1,5)`.
Pass `lowerInclusive` and `upperInclusive` to change the bounds. A null endpoint
is unbounded. `PgRange.Empty(23)` and `new PgMultirange(23, Array.Empty<PgRange>())`
are distinct from SQL NULL. Members retain their order and boundaries.
PostgreSQL may normalize them on the server.

| Subtype OID | PgRange | PgMultirange |
| --- | --- | --- |
| 23 | [int4range (3904)](types-matrix.md#oid-3904) | [int4multirange (4451)](types-matrix.md#oid-4451) |
| 1700 | [numrange (3906)](types-matrix.md#oid-3906) | [nummultirange (4532)](types-matrix.md#oid-4532) |
| 1114 | [tsrange (3908)](types-matrix.md#oid-3908) | [tsmultirange (4533)](types-matrix.md#oid-4533) |
| 1184 | [tstzrange (3910)](types-matrix.md#oid-3910) | [tstzmultirange (4534)](types-matrix.md#oid-4534) |
| 1082 | [daterange (3912)](types-matrix.md#oid-3912) | [datemultirange (4535)](types-matrix.md#oid-4535) |
| 20 | [int8range (3926)](types-matrix.md#oid-3926) | [int8multirange (4536)](types-matrix.md#oid-4536) |

## Geometric types

Each CLR type below has a default mapping in text and binary. Use doubles for
coordinates, line coefficients and radii. Text accepts PostgreSQL's standard
output forms shown here. Alternative SQL input spellings are outside this mapping.

| PostgreSQL type | CLR type | Example text |
| --- | --- | --- |
| [point (600)](types-matrix.md#oid-600) | `PgPoint` | `(1,-2)` |
| [lseg (601)](types-matrix.md#oid-601) | `PgLineSegment` | `[(1,-2),(0,3)]` |
| [path (602)](types-matrix.md#oid-602) | `PgPath` | `[(1,-2),(0,3)]` |
| [box (603)](types-matrix.md#oid-603) | `PgBox` | `(1,3),(0,-2)` |
| [polygon (604)](types-matrix.md#oid-604) | `PgPolygon` | `((1,-2),(0,3),(1,3))` |
| [line (628)](types-matrix.md#oid-628) | `PgLine` | `{1,-2,3}` |
| [circle (718)](types-matrix.md#oid-718) | `PgCircle` | `<(1,-2),3>` |

For a line, the coefficients represent Ax + By + C = 0. For a box, supply
the high corner first. Paths and polygons copy the points in order and require
at least one point. Set `PgPath.IsClosed` through the constructor. A closed
path uses outer parentheses and an open path uses square brackets.
These mappings cover built-in geometry only. PostGIS has separate extension types.

## Custom types

Try [a product code with value 42](extensions.md#a-private-binary-type)
to see how a private OID selects a handler.

Next, [inspect the messages carrying these values](concepts.md).

## Application-defined types

Use [caller-supplied registrations](extensions.md#enums-domains-and-composites)
for enums (CLR enum, size 4), domains (base CLR type and size) and composites
(ordered `PgComposite`, size -1). The registry does no catalog discovery.
Composites support the formats common to all fields. These OIDs vary by database
and do not appear in the built-in matrix.

## Full-text search values

If you previously registered custom handlers for 3614 or 3615, remove those
registrations before upgrading. These OIDs now have built-in mappings and
duplicate registration throws `ArgumentException` even with `defaultForClr: false`.
Convert your values to the types below and keep any application-specific
validation in your application.

[tsvector](types-matrix.md#oid-3614) (OID 3614) defaults to `PgTsVector`.
Supply unique lexemes in UTF-8 byte order. Each lexeme takes up to 256 strictly
increasing positions from 1 through 16383. Weight D is the default.
[tsquery](types-matrix.md#oid-3615) (OID 3615) defaults to `PgTsQuery`.
Compose Term, Not, And, Or and Phrase nodes. Phrase defaults to distance 1
and accepts 0 through 16384. A null root is an empty query, distinct from SQL NULL.
Both types have variable size and support text and binary.

{{sample:extension-imports full-text-fields}}

The example writes `'a':1A` and a prefix query restricted to weight A.
Lexemes are limited to 2047 UTF-8 bytes. Queries allow up to 32767 nodes
and 256 levels. Text input accepts quoted lexemes with doubled quotes and
escaped backslashes. Supply normalized values. Pgnoli does no stemming,
dictionary lookup or query execution.

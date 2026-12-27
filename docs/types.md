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

## Custom types

Try [a product code with value 42](extensions.md#a-private-binary-type)
to see how a private OID selects a handler.

Next, [inspect the messages carrying these values](concepts.md).

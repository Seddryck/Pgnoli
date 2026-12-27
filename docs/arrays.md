# Arrays and dimensions

Answer sends three rows. To send three integers in **one field**, describe
one array column and pass a single `PgArray` to the row builder. For example,
`new PgArray(23, new[] { 3 }, new object?[] { 42, 43, 44 })` represents
`{42,43,44}`.

## Select the column and element types

Choose an explicit field such as `int4[]` with
`new FieldDescription("items", 0, 0, registry.GetTypeByOid(1007), EncodingFormat.Binary)`.
The array OID 1007 selects the handler. Its element OID 23 selects int4.
Use `EncodingFormat.Text` for the same values in PostgreSQL array syntax.

## Index a two-dimensional array

For example, `new PgArray(23, new[] { 2, 2 }, new object?[] { 1, null, -2, 3 }, new[] { -1, 1 })`
represents `[-1:0][1:2]={{1,NULL},{-2,3}}`. Values follow row-major order,
with the last index varying fastest. Supply up to six positive lengths,
one lower bound per dimension (default 1), and exactly the corresponding
number of values. Use `new PgArray(23, Array.Empty<int>(), Array.Empty<object>())`
for `{}` and pass `null` to the row for SQL NULL.

## Distinguish array types

`PgArray` has no CLR default. For example, `text arrays`
use element OID 25 and `varchar arrays` use 1043.
Both use CLR strings. The handler quotes and escapes text elements, keeping
`"NULL"`, `""` and an unquoted `NULL` distinct. A CLR `byte[]` remains a
single bytea value. Each element uses the corresponding scalar handler and
inherits its supported formats and limitations.

In the two-dimensional example, index `[-1][2]` holds SQL NULL and
`[0][1]` holds -2. Compare that missing element with a
[missing field in Answer](results.md#handling-null-values).

## Character widths and delimiters

For `bpchar[]` (1014), use element OID 1042. A field modifier of 5
(`character(1)[]`) selects CLR `char`. Wider fields and the default
modifier of -1 use `string`. For example, `new PgType(1014, -1, 7)`
describes `character(3)[]`.

In text, `box[]` separates boxes and dimensions with semicolons.
For example, `{(1,2),(0,0);(2,1),(0,0)}` holds two boxes. Other built-in
arrays use commas. The handler quotes elements containing the delimiter,
braces or double quotes.

An empty array is `{}`. The `int4range[]` value `{"[1,4)",empty,NULL}`
contains a bounded range, an empty range and a null element.
In `int4multirange[]`, `{"{}",NULL}` contains an empty multirange and a
null element. See the [array OIDs and CLR types](types.md#arrays-of-characters-geometric-values-and-ranges).

[Back to Working with data](types.md#choose-a-family).

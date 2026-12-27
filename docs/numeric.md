# Numeric precision

Answer uses `int4` (OID 23) for 42. A different column may need a larger
range or a fractional part. Choose the PostgreSQL type before deciding
whether to send text or binary.

| Value | PostgreSQL type | CLR type |
| --- | --- | --- |
| Signed whole number | `int2`, `int4`, `int8` | `short`, `int`, `long` respectively |
| Approximate measurement | `float4`, `float8` | `float`, `double` respectively |
| Exact decimal within CLR range and precision | `numeric` (OID 1700) | `decimal` |

## Check the scale

Suppose Answer returns a price of `0.0001m`. Its scale is four, the number
of digits after the decimal point. Rounding it to three places gives zero.
For `1.23456m` the scale is five. The binary numeric writer carries the
scale of each supplied decimal. Earlier writers always sent scale three.

When reading a PostgreSQL numeric column, check that its largest values
and smallest increments fit in a CLR `decimal`. Changing the wire format
doesn't increase the precision of the receiving CLR type.

[Back to Working with data](types.md#choose-a-family).

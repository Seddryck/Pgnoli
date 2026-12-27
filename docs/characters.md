# Character types and encoding

Answer's label is a C# `string`, so its default PostgreSQL type is
`varchar` (OID 1043). For `text`, select OID 25 explicitly through
`session.Registry.GetTypeByOid(25)`. Use `name` for identifiers up to
63 UTF-8 bytes.

## Which char does the client expect?

A CLR `char` and `FieldDescription.BpChar` select SQL `character(1)`
(OID 1042, modifier 5). Other `bpchar` widths use `string` and preserve
trailing spaces. PostgreSQL's internal `"char"` (OID 18) holds one byte.
Select it explicitly and supply a CLR `char` between 0 and 255.

Try the same value in two binary columns in a separate
[console project](quickstart.md).

```csharp
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Options.DateStyles;
using Pgnoli.Types.TypeHandlers;

var factory = new TypeHandlerFactory(new DateStyleFactory().Instantiate("ISO, YMD"));

var letter = FieldDescription.BpChar("letter", EncodingFormat.Binary);
var code = new FieldDescription("code", 0, 0,
    factory.Registry.GetTypeByOid(18), EncodingFormat.Binary);
var schema = RowDescription.Message.With(letter).With(code).Build();
var rows = new DataRowSerializer(schema.Payload.Fields, factory);
Console.WriteLine(Convert.ToHexString(rows.Build('é', 'é').GetBytes()));
```

Read the last eleven bytes as `00000002 C3A9 00000001 E9`. The first
field has two UTF-8 bytes. The second has the single byte with value 233.

## NUL, NULL and empty strings

Writing `'\0'` or a string containing an embedded NUL to `bpchar` throws
`FormatException` in both text and binary formats. Internal `"char"` accepts
byte zero. To represent a missing label, pass `null` to the row builder.
For a present but empty varchar, pass `""`. Compare the
[three labels in Answer](results.md#handling-null-values).

[Back to Working with data](types.md#choose-a-family).

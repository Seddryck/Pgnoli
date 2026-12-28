# Custom messages and types

Use a separate [console project](quickstart.md) for each example. Both use the public
API available to a consuming application.

## A private message

Suppose both peers agree to a diagnostic marker with tag `~`, length 8 and
one big-endian Int32. This tag is only an example. Check the PostgreSQL message definitions
for collisions in the relevant direction and phase. Negotiate the extension
outside the standard exchange. For an opted-in peer, have the host inspect
the tag at a [frame boundary](concepts.md), buffer the complete bounded frame
and route that tag to Marker.Decode. Otherwise use FrontendParser.

{{sample:extension-imports send-marker marker}}

Expect `7E000000080000002A = 42`. CodeMessage checks the tag. The serializer
owns the length. The override writes just the payload to the supplied buffer.
Decode checks that the input contains exactly one frame. A wrong tag, a
truncated frame and passing this extension to the standard parser all throw.

### Contributing built-in dispatch

Applications cannot add parser registrations at runtime. To propose a standard
message, add its implementation in Pgnoli/Messages, wire its tag and discriminator
into [FrontendParser.DecodeFrame](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli/Messages/Frontend/FrontendParser.cs)
or [BackendParser.DecodeFrame](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli/Messages/Backend/BackendParser.cs)
and add [dispatch and independent frame tests](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.Testing/CompatibilityTest.cs).
Use `dotnet test Pgnoli.Testing -f net8.0 --filter "FullyQualifiedName~CompatibilityTest|FullyQualifiedName~FramingTest"`.

## A private binary type

Assume a client and server have agreed that example OID 51001 identifies a
four-byte product code. Resolve the real OID in your deployment. Create a
registry for this application, then use it for the schema and the handlers.

{{sample:extension-imports register-code product-code}}

The complete row is `440000000E0001000000040000002A`. One non-null field carries
a length of four and the code 42. A SQL NULL bypasses the handler. Reusing the
serializer must also work after a NULL.

Omitting the text factory makes text selection throw NotSupportedException.
A missing binary factory similarly rejects binary. Supply at least one.
Here ProductCode has its own CLR default. For another OID with an existing
CLR default use `defaultForClr: false` and an explicit field. Duplicate OIDs
and duplicate defaults fail. Configure the registry before sharing it.
For a comma-delimited array of product codes, call
`var codes = registry.RegisterArray(51002, 51001);` after registering the scalar.
Use the array OID from your database in place of 51002. Pass `codes` as the
field type and build a `PgArray` with element OID 51001. This example supports
binary arrays because the product code provides only a binary handler.

For ranges of product codes, call `registry.RegisterRange(51003, 51001)`
and then `registry.RegisterMultirange(51004, 51003)` with your database's OIDs.
Use the returned metadata for each field. Both inherit the binary-only mapping.
A value such as `new PgRange(51001, new ProductCode(42), null)` has no upper bound.

Review [type selection](types.md) and configure `PgTypeRegistry` before creating your session.

Run `dotnet test Pgnoli.ConsumerTests -f net8.0 --filter FullyQualifiedName~ExtensionTest`
to verify bytes, reuse, NULL handling and rejection cases.

## Enums, domains and composites

Replace the example OIDs with your database's OIDs. Register dependencies
first and list composite fields in wire order, omitting dropped columns.

{{sample:extension-imports custom-fields}}

Enum labels are case-sensitive UTF-8 strings in both formats. Missing labels
raise FormatException on read and unmapped values raise InvalidCastException
on write. A domain keeps its own field OID and uses the base CLR value and
handlers. It leaves constraints to PostgreSQL. Use explicit fields for domains
and composites. Nested composites use another PgComposite as the field value.
A null field has no text between separators or binary length -1. Empty strings
use two quotes or binary length zero. Unknown OIDs raise KeyNotFoundException.

When registering a domain or composite by OID, Pgnoli has no declared width
for `bpchar` (1042). Use `string` for these values, including `character(1)`.
The top-level CLR default for `char` remains `character(1)`.

# Custom messages and types

Use a separate [console project](quickstart.md) for each example. Both use the public
API available to a consuming application.

## A private message

Suppose both peers agree to a diagnostic marker with tag `~`, length 8 and
one big-endian Int32. This tag is only an example. Check the PostgreSQL message definitions
for collisions in the relevant direction and phase. Negotiate the extension
outside the standard exchange. Only select the configured parser after
both peers opt in. Keep using the default parser for other peers.

{{sample:extension-imports send-marker marker}}

Expect `7E000000080000002A = 42`. If you previously inspected each tag
before calling `FrontendParser`, remove that branch. Register the existing
`Marker.Decode` method and send the whole input through the configured
parser. Advance by `consumed` to read the next message.

The parser waits for one complete frame and passes an owned byte array,
including the tag and length, to the private decoder. Return the registered
type for exactly those bytes. The message's `ReadPayload` consumes the payload
and `WritePayload` writes only that payload. A decoder that returns null,
changes the frame or reports an inconsistent length fails parsing.

### Choosing a decoder

Configure a `PgMessageRegistry` before constructing a parser. The first parser
freezes it. Share that registry only with connections using the same private
agreement. Use a separate parser per connection and thread-safe decoder
callbacks. Adding a registration to a frozen registry throws
`InvalidOperationException`. Duplicate and overlapping selectors throw
`ArgumentException`.

- For client messages use `RegisterFrontend`. A private tag may have distinct
  decoders for different phases, for example
  `registry.RegisterFrontend<Marker>('~', Marker.Decode, ProtocolPhase.Ready)`.
  A registration covering every phase would overlap these.
- For server messages pass the registry to `new BackendParser(session, registry)`.
  Opposite directions may use the same tag. To extend authentication, use
  `registry.RegisterBackend<CustomAuthentication>('R', 1001, CustomAuthentication.Decode)`.
  The discriminator is the first big-endian Int32 in the payload.
- For an untagged request use
  `registry.RegisterStartup<CustomStartup>(12345678, CustomStartup.Decode)`.
  Exact request codes take precedence over the version fallback. Standard
  request codes and the 3.x version range are reserved.

For a custom loop set `parser.Context = dispatcher.DecodeContext` before
each read. This carries the protocol phase and the expected response to
the outstanding challenge, including the interpretation of frontend `p`.
The state machine exposes the same `DecodeContext` for direct use.
In Pgnoli.Server pass the registry to `new FrontendMessageReader(input, registry)`
or set `PgTransportOptions.Messages` for the stream overload.
`PgConnection.RunAsync` updates the reader after each dispatch.

Registration selects a decoder. It cannot grant permission to execute a
message or change the protocol state machine. A host supporting private
operations must handle them in its own loop after checking the negotiated
extension and current state. The standard dispatcher rejects unexpected
messages. See the [consumer tests](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.ConsumerTests/MessageRegistryTest.cs).

### Contributing built-in dispatch

Add standard messages to [the built-in registry](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli/Messages/PgMessageRegistry.BuiltIns.cs)
and add [independent wire fixtures](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.Testing/CompatibilityTest.cs).
The read-only `PgMessageRegistry.BuiltIns` inventory excludes private registrations.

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

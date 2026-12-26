# Protocol design and migration

## Upgrading parameterized Bind exchanges

This release writes four-byte parameter lengths and includes a format code when a single format applies to all parameters. Earlier Pgnoli versions used two-byte lengths and omitted that shared code. The layout is not negotiated. A mixed pair of Pgnoli versions can fail to decode a parameterized Bind.

For Pgnoli-to-Pgnoli connections, pause new parameterized requests and drain in-flight exchanges before switching versions. Upgrade the reader and writer together, reconnect, then verify text, shared binary and NULL parameters before resuming traffic. To roll back, drain again and restore both peers together. Rebuild any queued Bind frames with the matching writer. Standard PostgreSQL peers already use the four-byte layout.

## Snapshot semantics

Builders are reusable. Each Build captures its own state. Treat a built or parsed message as a snapshot. GetBytes returns a copy. Collections on message payloads now expose read-only interfaces. To change a query, parameter, option or field, configure a builder and build another message. Query, Execute and authentication payloads no longer have public setters. To change binary parameters, call WithParameter with the new bytes.

## Type registration

Configure a PgTypeRegistry before passing it to RowDescription.Using(registry) and new TypeHandlerFactory(style, registry). Register<T> takes metadata, a text handler factory receiving the date style, and a binary handler factory. Pass null for an unsupported format. Use defaultForClr: false to add another OID for an existing CLR type. Explicit field types always select by OID and format. The previous protected dictionary of factories is replaced by constructor injection of the registry.

Duplicate OIDs and duplicate CLR defaults throw ArgumentException. Unknown OIDs throw KeyNotFoundException. Unsupported formats throw NotSupportedException. A CLR type without a default raises InvalidCastException.

## Framing and serialization

Build() and GetBytes() continue to produce complete frames. MessageSerializer.Serialize(message) writes a fresh frame from the payload. Length includes the four-byte wire length and excludes any message tag. Read() remains available for byte-array constructors and returns the total consumed byte count, including the tag. Repeated calls leave the decoded message unchanged. Message subclasses can still override GetPayloadLength, but serialization measures the actual output and no longer calls that hook. Custom subclasses should use the buffer passed to their payload methods in place of the old protected Buffer property.

## Reusing a row serializer

Create one serializer for an ordered result schema and a set of connection settings. Construct another when field metadata, formats or date style change.

```csharp
var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
var first = rows.Build(42);
var second = rows.Build(43);
var decoded = rows.Read(first.GetBytes());
```

DataRowPayload now holds only Values. Retain the schema and settings separately if you previously accessed them through the payload. The original DataRowBuilder(fields, handlers) still works. For reuse, pass the serializer to DataRowBuilder or use rows.Build directly. Use With(null) or an explicit (object?)null argument to represent a SQL NULL. Handlers receive one length-prefixed non-null field. Custom handlers must support repeated use and custom values should be immutable.

## Reading batched input

FrontendParser.TryParse accepts a ReadOnlySpan<byte>. On success, advance by the consumed byte count, including the optional tag. The message owns only its frame, so the input can immediately be reused. Incomplete input returns false and consumes zero bytes. Keep those bytes and append more input before retrying. Malformed complete messages throw. Parse(byte[], start, out length) remains available for complete messages.

In a server receive loop, set a per-connection limit for pending bytes and a deadline for completing each frame. After every successful parse, discard the consumed prefix and process any buffered remainder. If parsing needs more data, read only within the remaining budget and deadline. Close the connection when either limit is reached or a complete frame is malformed. Retrying unchanged bytes cannot recover from malformed input.

Run `dotnet test Pgnoli.ConsumerTests --filter FullyQualifiedName~BatchAllocationsGrowLinearly --logger "console;verbosity=detailed"` to measure cumulative thread allocations for increasing batch sizes. The measurement excludes input construction.

## Construction conventions

Use Create for messages whose fields can all be supplied in one call. Each call returns a fresh snapshot. No shared singleton state is exposed. Use a fluent builder for optional or repeated configuration such as parameters, fields and startup options. Existing builder entry points remain available with no removal scheduled.

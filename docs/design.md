# Protocol design and migration

Start with the [upgrade checklist](#upgrading-parameterized-bind-exchanges)
for a deployed server. See [the ownership rules](#snapshot-semantics) and
[performance notes](#reading-batched-input) when implementing the host.
Verify your package against the [compatibility guide](compatibility.md).

## Connection sequencing

[ProtocolStateMachine](protocol.md) is optional. It owns a single SessionContext
from Startup through disconnect and returns ordered frames to the writer.
Existing parsers, serializers and direct SessionContext callers keep their APIs.
See the [transition table](protocol.md#transition-table) before moving a host
from manual dispatch.

## Upgrading Parse parameter counts

`Parse.ParsePayload.ParameterCount` now returns `int` instead of `short`.
Recompile consumers of this property and use `int` or `var` for the count.
The field still occupies two bytes on the wire. Values from 32,768 through
65,535 now decode as positive counts. The count describes the supplied type
OIDs, which can be fewer than the parameters referenced by the statement.

## Upgrading parameterized Bind exchanges

The layout documented here writes four-byte parameter lengths and includes a format code when a single format applies to all parameters. Earlier Pgnoli versions used two-byte lengths and omitted that shared code. The layout is not negotiated. A mixed pair of Pgnoli versions can fail to decode a parameterized Bind.

For Pgnoli-to-Pgnoli connections, pause new parameterized requests and drain in-flight exchanges before switching versions. Upgrade the reader and writer together, reconnect, then verify text, shared binary and NULL parameters before resuming traffic. To roll back, drain again and restore both peers together. Rebuild any queued Bind frames with the matching writer. Standard PostgreSQL peers already use the four-byte layout.

Before reopening traffic, capture these three complete unnamed-portal frames
and check that the receiving peer reads a single value followed by the text
result code. Check fresh serialization too. Do not select a layout by guessing
from the bytes. Identify both deployed builds before the change.

| Input | Expected Bind frame in hex |
| --- | --- |
| Text 42 | `420000001400000000000100000002343200010000` |
| Shared binary int4 42 | `42000000180000000100010001000000040000002A00010000` |
| Text NULL | `4200000012000000000001FFFFFFFF00010000` |

Run `dotnet test Pgnoli.ConsumerTests -f net8.0 --filter FullyQualifiedName~MigrationTest`
and `dotnet test Pgnoli.Testing -f net8.0 --filter FullyQualifiedName~BindTest`.
Compare with the [extended query tutorial](queries.md#prepared-statements).
Check a queued frame's producing version before replay after rollback.

## Snapshot semantics

Builders are reusable. Each Build captures its own state. Treat a built or parsed message as a snapshot. GetBytes returns a copy. Collections on message payloads now expose read-only interfaces. To change a query, parameter, option or field, configure a builder and build another message. Query, Execute and authentication payloads no longer have public setters. To change binary parameters, call WithParameter with the new bytes.

Replace assignment to a query's SQL property with `var next = Query.Create("SELECT 2")`.
For an Execute limit, use `Execute.Create("p", 10)`. For a parameter, rebuild
with `Bind.UnnamedPortal.WithParameter(EncodingFormat.Text, bytes).Build()`.
A snapshot copies the wire data. Mutable objects supplied as custom CLR field
values still need application-level ownership rules.

## Type registration

Configure a PgTypeRegistry before passing it to RowDescription.Using(registry) and new TypeHandlerFactory(style, registry). Register<T> takes metadata, a text handler factory receiving the date style, and a binary handler factory. Pass null for an unsupported format. Use defaultForClr: false to add another OID for an existing CLR type. Explicit field types always select by OID and format. The previous protected dictionary of factories is replaced by constructor injection of the registry.

Duplicate OIDs and duplicate CLR defaults throw ArgumentException. Unknown OIDs throw KeyNotFoundException. Unsupported formats throw NotSupportedException. A CLR type without a default raises InvalidCastException.

### Built-in field formats

These mappings support text and binary fields. Use `RowDescription.Using(registry).With<T>(name, format)`
for a CLR default. For an explicit OID, pass a `FieldDescription` to `With`.

| PostgreSQL type | OID | CLR value |
| --- | ---: | --- |
| money | 790 | `PgMoney` with signed 64-bit minor units and [C-locale text](types.md#money-and-object-identifiers) |
| oid | 26 | `uint` with unsigned decimal text |
| [reg* aliases](types.md#money-and-object-identifiers) | explicit | `uint` with numeric text only |
| "char" | 18 | `char` with explicit OID, one byte |
| bpchar | 1042 | `char` for character(1), `string` for other widths |
| timestamptz | 1184 | `DateTimeOffset` by default |
| uuid | 2950 | `Guid` in standard hyphenated text or 16 network-order bytes |
| text | 25 | `string` with explicit OID |
| name | 19 | `string` with explicit OID, up to 63 UTF-8 bytes |
| bytea | 17 | `byte[]` |
| json | 114 | `PgJson` |
| jsonb | 3802 | `PgJsonb`, binary version 1 |
| jsonpath | 4072 | `PgJsonPath`, binary version 1 |
| xml | 142 | `PgXml` |
| bit | 1560 | `PgBit` |
| varbit | 1562 | `PgVarbit` |
| inet | 869 | `PgInet` |
| cidr | 650 | `PgCidr` |
| macaddr | 829 | `PgMacaddr` |
| macaddr8 | 774 | `PgMacaddr8` |
| interval | 1186 | `PgInterval` or locally declared `TimeSpan` |
| timetz | 1266 | `DateTimeOffset` via `FieldDescription.TimeTz` |

```csharp
var registry = new PgTypeRegistry();
var format = EncodingFormat.Binary;
var schema = RowDescription.Using(registry)
    .With<Guid>("id", format)
    .With(new FieldDescription("label", 0, 0, registry.GetTypeByOid(25), format))
    .With<PgJsonb>("attributes", format)
    .With(new FieldDescription("flags", 0, 0, new PgType(1560, -1, 3), format))
    .Build();
```

Ordinary strings still default to varchar. Bytea text writes lowercase `\x` hex.
It accepts hex pairs with optional whitespace between pairs, or escape format
with literal UTF-8 characters, doubled backslashes and three-digit octal escapes
from `\000` through `\377`. An empty byte array writes as `\x` in text.

Document wrappers retain the original string in `Value`. JSON uses System.Text.Json
syntax checks. `PgJsonPath` rejects blank expressions and NUL but leaves path syntax
and evaluation to PostgreSQL. XML accepts content fragments including empty content and prohibits DTDs.
Bit wrappers take a string of zeros and ones. A nonnegative modifier specifies the
exact bit count for bit and the maximum for varbit. Use -1 for no length constraint.

Network values take an IPAddress and prefix length. Inet defaults to a host prefix.
CIDR requires zero host bits. Use dotted decimal IPv4 or unscoped IPv6 and
colon-separated MAC octets. MAC wrappers take a PhysicalAddress of 6 or 8 bytes.

Wire schemas and explicit interval OIDs now decode to `PgInterval(Months, Days, Microseconds)`.
Use `With<TimeSpan>` or `FieldDescription.Interval` for the duration conversion, which
rejects calendar months. Interval text supports PostgreSQL's default `IntervalStyle=postgres`.
Interval and timetz are independent of DateStyle. Timetz reads an explicit offset
(±HH or ±HH:MM) within DateTimeOffset's range, anchors the date at 2000-01-01
and writes only the local time and offset. DateTimeOffset still defaults to timestamptz.

## Startup transport

Use the stream overload of `PgConnection.RunAsync` with `PgTransportOptions`
and a factory that receives the output and frontend reader. Dispose the
original stream on every exit. The connection loop owns the upgraded stream
and pipes. The factory runs only after transport selection and receives the
reader to use for COPY. Existing pipe callers retain control of negotiation.

By default the stream overload permits plaintext and answers encryption
requests with N. Set `RequireEncryption` to reject plaintext. Supply
`Tls` as a factory for fresh server authentication options with a certificate.
Enable `AllowDirectTls` to accept TLS before startup with mandatory
`postgresql` ALPN. For GSS, supply `UpgradeGssAsync` to perform the
handshake and return a protected duplex stream. Leave the input open.
After a refusal clients can try the other transport. A failed handshake
ends the connection. See the [loopback TLS tests](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.InteropTests/StartupTests.cs).

## Cancellation and protocol negotiation

Create one `QueryCancellationRegistry` per host. Set `PgTransportOptions.Cancel`
to `registry.Cancel` and initialize each `MessageDispatcher` with
`Cancellations = registry`. The registry adds BackendKeyData after successful
authentication, so omit that setting from the authentication handler.
Dispose each dispatcher on disconnect. The connection loop does this automatically.

Observe the handler token in Query, Execute and streaming producers. Stop
remaining work when it is cancelled. Report transaction changes before
propagating cancellation. The dispatcher sends SQLSTATE 57014 on the original
connection. Simple queries get immediate readiness. Extended queries wait for
Sync. This recovery requires every started output write to have completed
successfully. If cancellation interrupts a write, the dispatcher propagates
the exception and disposes the session. Close the transport because the peer
may already have received part of the frame.
COPY adapters use the connection token. See the [Npgsql cancellation test](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.InteropTests/CancellationTests.cs).

Choose `ProtocolVersions.V3_0` (default), `V3_2` or `Both` on the state
machine or dispatcher. For example, use
`new MessageDispatcher(ProtocolVersions.Both, output, authentication: login)`
in the connection factory. The effective version is per session.
[Compare the three policies](tutorials.md#protocol-version-negotiation).

{{sample:protocol-versions}}

For protocol **3.0**, pass the
`ProcessId` and `SecretKey` from `BackendKeyData.Payload` to
`CancelRequest.Create(processId, secretKey)`. The 16-byte untagged frame
contains the length, request code 80877102, process ID and key as four
big-endian 32-bit integers. Treat the key as opaque and keep it out of logs.
For **3.2**, the registry issues 32 random bytes. Both messages accept
4 through 256 bytes in their span-based `Create` overloads. Read a copy
with `Payload.GetSecretKeyBytes()`. The legacy integer accessor throws
for larger keys. The cancellation connection has no negotiated version,
so its frame length determines the key length. The registry checks the
entire key against the target session.

`GSSENCRequest.Create()` builds the eight-byte untagged request
`0000000804D21630` (code 80877104). The frontend parser distinguishes both
requests from SSL and Startup by code. The host handles encryption,
authentication and the actual cancellation.

For a backend reply, use
`NegotiateProtocolVersion.Message(0x00030000).WithOption("_pq_.example").Build()`.
The `v` frame carries the full 32-bit version word as sent by
[PostgreSQL](https://github.com/postgres/postgres/blob/REL_17_STABLE/src/backend/tcop/backend_startup.c),
then a 32-bit count and that many NUL-terminated UTF-8 option names.
`Payload.SupportedVersion` preserves the received word and
`Payload.UnrecognizedOptions` retains order and duplicates. Use the negotiated version
when issuing BackendKeyData.

## Framing and serialization

Build() and GetBytes() continue to produce complete frames. MessageSerializer.Serialize(message) writes a fresh frame from the payload. Length includes the four-byte wire length and excludes any message tag. Read() remains available for byte-array constructors and returns the total consumed byte count, including the tag. Repeated calls leave the decoded message unchanged. Message subclasses can still override GetPayloadLength, but serialization measures the actual output and no longer calls that hook. Custom subclasses should use the buffer passed to their payload methods in place of the old protected Buffer property.

For a custom tagged message, move writes such as `Buffer.WriteInt(value)`
into `protected override void WritePayload(Pgnoli.Buffer buffer)` and call
`buffer.WriteInt(value)` there. Read from the provided buffer in ReadPayload.
The serializer writes framing and checks consumption. A payload method that
writes another length will corrupt the frame. See the [complete extension](extensions.md#a-private-message).

The two parsers use [PgMessageRegistry](extensions.md#choosing-a-decoder) to
choose a decoder after locating the frame boundary. Built-in decoders use
the bounded span directly. A private decoder receives its own array.
The frozen registry holds no session or row state. Keep the backend schema
and frontend decode context on their respective connections.

## Reusing a row serializer

Create one serializer for an ordered result schema and a set of connection settings. Construct another when field metadata, formats or date style change.

```csharp
var rows = new DataRowSerializer(schema.Payload.Fields, handlers);
var first = rows.Build(42);
var second = rows.Build(43);
var decoded = rows.Read(first.GetBytes());
```

DataRowPayload now holds only Values. Retain the schema and settings separately if you previously accessed them through the payload. The original DataRowBuilder(fields, handlers) still works. For reuse, pass the serializer to DataRowBuilder or use rows.Build directly. Use With(null) or an explicit (object?)null argument to represent a SQL NULL. Handlers receive one length-prefixed non-null field. Custom handlers must support repeated use and custom values should be immutable.

When migrating, retain `schema.Payload.Fields` and the factory next to the
session's serializer. Read `decoded.Payload.Values[0]` for the first value.
If a client changes DateStyle, construct a new factory from the new style and
the existing registry, then construct a new serializer from the retained fields
and that factory. This prevents a cached handler from using the previous style.
See the [mixed-format example](types.md#encode-and-read-a-mixed-row).

## Reading batched input

FrontendParser.TryParse and BackendParser.TryParse accept a ReadOnlySpan<byte>. On success, advance by the consumed byte count, including the optional tag. The message owns only its frame, so the input can immediately be reused. Incomplete input returns false and consumes zero bytes. Keep those bytes and append more input before retrying. Malformed complete messages throw. Parse(byte[], start, out length) remains available for complete messages. BackendParser.Parse(byte[]) reads the first frame at offset zero. The caller supplies the [connection context](concepts.md#reading-server-replies). Unsupported backend tags and authentication subtypes throw MessageUnexpectedCodeException.

In a server receive loop, set a per-connection limit for pending bytes and a deadline for completing each frame. After every successful parse, discard the consumed prefix and process any buffered remainder. If parsing needs more data, read only within the remaining budget and deadline. Close the connection when either limit is reached or a complete frame is malformed. Retrying unchanged bytes cannot recover from malformed input.

Run `dotnet test Pgnoli.ConsumerTests --filter FullyQualifiedName~BatchAllocationsGrowLinearly --logger "console;verbosity=detailed"` to measure cumulative thread allocations for increasing batch sizes. The measurement excludes input construction.
Use Release and a single installed target for repeatability. The test warms up,
then measures 500, 1,000 and 2,000 Sync frames with `GC.GetAllocatedBytesForCurrentThread`.
It checks that doubling frame count raises allocations by less than 2.5 times.
This detects repeated copying of the unread suffix. It does not measure live
memory, throughput, socket costs or other threads. Owning a frame and copying
the output still allocate. Keep pending input bounded even when most frames are small.
See [incremental parsing](concepts.md#handle-short-reads).

## Asynchronous message streaming

Install `Pgnoli.Server` to use a duplex connection. The host owns the pipes,
supplies a per-connection dispatcher and sets deadlines through cancellation.
The [duplex consumer test](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.ConsumerTests/AsyncStreamingTest.cs)
shows the complete exchange.

```csharp
var reader = new FrontendMessageReader(connection.Input, maxFrameBytes: 16 * 1024 * 1024);
IMessageOutput output = new BackendMessageWriter(connection.Output, flushThreshold: 64 * 1024);
using var dispatcher = new MessageDispatcher(output, authentication: login, simple: queries, extended: portals);
while (await reader.ReadAsync(token) is { } message)
{
    if (await dispatcher.DispatchAsync(message, token) == ProtocolAction.Terminate)
        break;
    reader.Context = dispatcher.DecodeContext;
}
```

Supply your [authentication and query handlers](protocol.md#optional-handlers).
This example handles queries without COPY. The adapters live in `Pgnoli.Server`.
The core dispatcher awaits `IMessageOutput.FlushAsync` on frontend Flush
(`4800000004`) without adding ReadyForQuery. Update the reader after every
dispatch so even buffered replies use the current challenge. The host completes
both pipe ends, including on failure.

For direct parsing, core `FrontendParser.TryParse(ReadOnlySequence<byte>, out message,
out consumed, maxFrameBytes)` accepts segmented input. The optional limit defaults
to `int.MaxValue` here and 16 MiB in the pipe reader. It includes the tag and
length bytes. An oversized header throws `InvalidDataException` before waiting
for the payload. Incomplete frames stay in the pipe. Only the header is copied
while waiting. A complete split frame uses temporary pooled storage. Each
message owns its frame after the pipe advances. Configure the producer's
buffer and pause thresholds separately to bound queued data across frames.

The reader returns null between frames at EOF and throws `EndOfStreamException`
for a truncated frame. Malformed frames raise the usual parser exceptions.
Close on these failures. A cancelled read consumes nothing and can be retried.

`WriteAsync` queues one complete snapshot and awaits a flush once pending
bytes reach the threshold (64 KiB by default). Allow room for one additional
frame. Explicitly flush smaller batches before waiting for a client response.
A pre-cancelled write queues nothing. A flush waits for pipe backpressure and
reports peer completion with `IOException` or cancellation with
`OperationCanceledException`. Bytes may already be visible after a failed
or cancelled flush. Close the connection without replaying the batch.

## Construction conventions

Use Create for messages whose fields can all be supplied in one call. Each call returns a fresh snapshot. No shared singleton state is exposed. Use a fluent builder for optional or repeated configuration such as parameters, fields and startup options. Existing builder entry points remain available with no removal scheduled.

## Writing results with Pgnoli.Server

Return `PgResponseWriter.Stream` from your execution hook. The callback receives
one sequential writer for this request. The [consumer example](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.ConsumerTests/DispatcherTest.cs)
projects records using the session registry and DateStyle.

```csharp
public override ValueTask<QueryResult> ExecuteAsync(SessionContext session, Query query, CancellationToken token)
    => new(PgResponseWriter.Stream(async (response, ct) =>
    {
        await using var rows = await response.ResultSet()
            .With<int>("id").With<string>("name").BeginAsync(ct);
        await rows.WriteRowAsync(ct, 1, "Alice");
        await rows.WriteRowAsync(ct, 2, "Bob");
        await rows.CompleteAsync(ct);
    }));
```

For a simple query this sends one description, two rows and `SELECT 2`.
A result with no rows completes with `SELECT 0`. Use a null element for SQL
NULL and an empty string for an empty value. Use `With(FieldDescription)`
for an explicit OID or pass a format to `With<T>`. The writer resolves handlers
once per schema. Finish one result before beginning another.

- For one value, await `response.WriteScalarAsync("answer", 42, ct)`.
- For either enumerable interface, await
  `response.WriteResultAsync(people, s => s.Column("id", p => p.Id).Column("name", p => p.Name), ct)`.
  Each row write finishes before the next item is requested.
- For commands, await `response.CompleteAsync("CREATE TABLE", ct)` or
  `response.CompleteAsync("UPDATE", 12, ct)`.
- For an application failure, await `response.ErrorAsync("42P01", "Table does not exist", ct)`
  and return. This ends the response, even mid-result. The dispatcher sends the
  error and follows the state machine's recovery decision.

For extended queries, provide fields at Prepare. Describe sends metadata.
In Execute, await `response.BeginPortalAsync(ct)` to use the bound formats
without another description. For a limited Execute retain the cursor by portal,
write up to the requested count and call `rows.SuspendAsync(ct)` if more rows
remain. Resume with a new writer on the next Execute. Call `rows.CompleteAsync(ct)`
at exhaustion for the cumulative count. Sync controls readiness.

Disposal sends nothing. Returning an unfinished result, completing twice or
writing to a closed result throws. Propagate producer, cancellation and output
exceptions and close the connection without retrying partial writes.
For custom framing use the low-level serializers and your own connection loop.
Adapters for data readers, tables and Arrow are outside the writer.

## Chunked COPY TO STDOUT

For clients that read across frame boundaries, return `CopyOutStream.Export`
from a simple Query or extended Execute handler. This opt-in extension uses
`Pgnoli.Server`, `Pgnoli.Handlers` and `Pgnoli.Messages`. Here the caller
supplies a readable stream of two-column CSV and a logical row count.

{{sample:copy-out}}

{{sequence:Query CopyOutResponse CopyData:zero-or-more CopyDone CommandComplete ReadyForQuery}}

The producer can also await `destination.WriteAsync(bytes, token)` directly.
Keep the source open until dispatch finishes. The destination is write-only
and non-seekable. It combines short writes into 64 KiB payloads by default.
Set `payloadSize` in bytes to tune the limit. Await writes sequentially for
backpressure. `FlushAsync` sends any partial chunk and flushes the transport.

Return the logical row count to send any remaining data, CopyDone and
`COPY n`. The dispatcher handles completion once and waits for Sync after
Execute. Leave disposal to the adapter. Throwing or disposing early aborts
the producer, discards buffered bytes and sends an error. Cancellation of
dispatch or a transport failure ends dispatch. Close the connection in that
case. The stream never owns the connection. For input, a host adapter reads
frontend CopyData until CopyDone (success) or CopyFail (abort).

[PostgreSQL's backend CopyData format](https://www.postgresql.org/docs/17/protocol-message-formats.html#PROTOCOL-MESSAGE-FORMATS-COPYDATA)
specifies one frame per row. Use the manual adapter and create a backend
`CopyData` per row for those clients. With chunking, CSV producers supply
all encoded text and separators, including CRLF. A single record can span
frames and one frame can contain several records.

For a custom Arrow export, use binary metadata and write a complete Arrow IPC
stream with schema, batches and end marker. Pgnoli adds no PostgreSQL tuple
framing or `PGCOPY` signature. Use Npgsql's `BeginRawBinaryCopyAsync` with
an Arrow reader that leaves the stream open. After Arrow ends, read the raw
stream to EOF to detect a late server error. The structured binary exporter
expects PostgreSQL binary tuples. The loopback tests use Npgsql 10.0.3 and
Apache.Arrow 23.0.0. Successful exports allow another command on the same
connection. In the late error case this Npgsql version closes the connection.

## Streaming COPY FROM STDIN

Return `CopyInStream.Import(format, reader.ReadAsync, consume)` from your
Query or Execute handler. Use the same `FrontendMessageReader` as the connection
loop so the importer sees bytes already buffered after the command. Await
dispatch before reading another command. The adapter flushes CopyInResponse
before the first read and leaves the connection and reader open.

The consumer receives a read-only, non-seekable stream and a cancellation
token. Read sequentially with `await stream.ReadAsync(buffer, token)`. Each
read can be short. The stream retains at most one frame of payload and
skips empty frames. For a nonempty buffer, zero means CopyDone. Keep the
decoder open across frames because even a UTF-8 character can span two.

Return a logical row count only after successful processing. The adapter
checks for CopyDone even when a decoder stops at its own end marker. Leave
the stream open when disposing an Arrow reader. Unconsumed data, early
stream disposal and decoder errors abort the import. CopyFail raises
`CopyFailException` with the client's `Reason` and produces SQLSTATE
`57014`, even if the consumer catches the exception. A disconnect before
CopyDone or dispatch cancellation ends the connection without success.

The dispatcher sends one completion or error and handles readiness just as
for export. After an import error it ignores leftover upload frames. A
simple query receives ReadyForQuery immediately. Execute waits for Sync.

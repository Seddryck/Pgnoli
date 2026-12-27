# Read one frame at a time

A frontend message travels from the client to the server. A backend message
travels back. Use `FrontendParser` for requests and `BackendParser` for responses.
Create one backend parser per connection with your own `IMessageContext`.
The parser reads the context and leaves updates to you. When a `RowDescription`
describes the next rows, set your context's `FieldDescriptions` to
`description.Payload.Fields.ToArray()` before parsing the first `DataRow`.
Keep its `TypeHandlerFactory` in sync with connection settings such as `DateStyle`.
With a known schema, you can also use `DataRowSerializer.Read` directly. See [wire examples](messages.md). The [message matrix](messages-matrix.md) separates
dispatch from serialization.

## Count bytes on the wire

The [PostgreSQL v3 format](https://www.postgresql.org/docs/17/protocol-message-formats.html)
uses big-endian integers. Pgnoli writes UTF-8 strings. Count encoded bytes,
including the zero byte that terminates a C string. One socket read might
contain part of a frame, one frame or several.

| Zero-based offsets | Bytes | Meaning |
| --- | --- | --- |
| 0 | `51` | Query tag Q |
| 1–4 | `00 00 00 0D` | Length 13 includes itself and excludes Q |
| 5–12 | `53 45 4C 45 43 54 20 31` | SELECT 1 |
| 13 | `00` | Terminator, 14 bytes consumed |
| 14–18 | `53 00 00 00 04` | Sync, 5 bytes consumed |

This pair illustrates framing. A normal simple query needs no Sync.
Startup packets omit the tag. In `00 00 00 08 04 D2 16 2F`, length 8 covers
the whole SSL request and the last four bytes encode 80877103. A v3.0 Startup
instead begins with a length, `00 03 00 00`, then key/value C strings and
a final zero. The frontend parser reads the four-byte discriminator
after the length. It routes 80877103 to SslRequest and protocol major 3 to
Startup. Other request codes or major versions raise `MessageUnexpectedCodeException`.

## Handle short reads

Run this in the [console project](quickstart.md). `Parse` expects a complete
first frame and throws on short input. The second pass simulates two reads.

{{sample:imports receive-loop}}

The first pass reports SELECT 1 and 14 bytes. The loop retains 7 bytes,
then consumes Query (14) and Sync (5) and retains 0. `TryParse` returning false
means zero consumption. Append to the pending suffix and try again. A malformed
length such as `53 00 00 00 03` throws even with `TryParse`. Close the connection
on a framing error. Replaying the same bytes cannot fix it.

The copies here make ownership visible. In a server, bound pending bytes and
time per frame, then compact the remaining span in a reusable input buffer.
A parsed message owns its frame. You can reuse the consumed prefix immediately.

## Send an independent response

Use `ReadyForQuery.Create('I')` for fixed arguments or a fluent builder for
optional settings or multiple fields. Each build captures a snapshot.
`GetBytes()` returns an independent copy. Keep that copy until the asynchronous
write completes. `MessageSerializer.Serialize` encodes the payload afresh.
Follow the [startup handshake](tutorials.md#startup-and-authentication),
[simple query](tutorials.md#simple-query) or [extended query](tutorials.md#parameterized-query).
See [ownership](design.md#snapshot-semantics) and [buffer reuse](design.md#reading-batched-input).

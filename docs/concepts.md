# Working with the wire

The [Answer server](quickstart.md) reads a `Query` and writes a
`RowDescription` followed by a `DataRow`. A traffic inspector sees both
directions. The same tag `C` means Close from a client and CommandComplete
from a server.

## Parsing client requests

`FrontendParser` reads the client side of the connection, including the
untagged startup packet. Use `Parse` for a complete message and `TryParse`
for the pending bytes in Answer's receive buffer.

## Reading server replies

A `DataRow` carries lengths and values. It gets column names, types and
formats from the preceding `RowDescription`. You can already inspect a
known row by passing its frame to `session.UseRows(schema.Payload.Fields).Read(frame)`.

> [!NOTE]
> The following optional example uses a package with a **public BackendParser**.
> Skip it if your package keeps that class internal. Answer runs without it.

Use one `BackendParser` per connection. Its `IMessageContext` supplies the current schema and type handlers. Keep the settings in sync with the connection, including `DateStyle`.

Use the [table program](assets/table.cs.txt) for this exercise. It creates
`session` directly. Add this local function to `Program.cs` and call
`Inspect();` immediately after creating `session`. It replays two server
frames in memory.

```csharp
void Inspect()
{
    var replies = new Pgnoli.Messages.Backend.BackendParser(session);
    var schema = RowDescription.Message.With<int>("n", EncodingFormat.Binary).Build();
    var frame = session.UseRows(schema.Payload.Fields).Build(42).GetBytes();

    var description = (RowDescription)replies.Parse(schema.GetBytes());
    session.UseRows(description.Payload.Fields);
    var row = (DataRow)replies.Parse(frame);
    Console.WriteLine(row.Payload.Values.Single());
}
```

The server console prints `42` when the client connects. Apply each new
description before decoding its rows. Use a separate context when observing
another connection.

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

Run this in a separate [console project](quickstart.md). `Parse` expects a complete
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

## Serializing outgoing messages

Use `ReadyForQuery.Create('I')` for fixed arguments or a fluent builder for
optional settings or multiple fields. Each build captures a snapshot.
`GetBytes()` returns an independent copy. Keep that copy until the asynchronous
write completes. `MessageSerializer.Serialize` encodes the payload afresh.
Follow the [startup handshake](tutorials.md#startup-and-authentication),
[simple query](queries.md#simple-queries) or [extended query](queries.md#prepared-statements).
See [ownership](design.md#snapshot-semantics) and [buffer reuse](design.md#reading-batched-input).


## Custom messages

When you control both ends, you can agree on a private tag. Try
[writing a diagnostic marker](extensions.md#a-private-message) with the
same integer 42.

[Explore the examples](examples.md).

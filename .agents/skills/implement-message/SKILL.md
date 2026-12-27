---
name: implement-message
description: Add or change a PostgreSQL frontend or backend message in Pgnoli and test its framing, payload, parser dispatch and public construction API. Use implement-typehandler for individual field values.
---

# Implement a protocol message

## Establish the wire contract

Check the [PostgreSQL message formats](https://www.postgresql.org/docs/17/protocol-message-formats.html) for the requested version and [Pgnoli’s framing rules](../../../docs/design.md#framing-and-serialization). Identify the direction, protocol phase, tag or startup discriminator, ordered fields, counts and terminators. Check for reused tags within the relevant direction. Write down at least one complete frame independently of the production encoder.

For example, a frontend `Flush` has no payload. Its wire length includes the four length bytes and excludes the tag. Use these cases to verify dispatch and framing.

| Input in hex | Expected `FrontendParser.TryParse` behavior |
| --- | --- |
| `48000000` | Return false with zero bytes consumed. |
| `48000000045300000004` | Read a Flush with length 4, consume 5 bytes and leave a complete Sync. |
| `480000000500` | Throw `MessageNotFullyConsumedException` for the extra payload byte. |

## Implement the payload and dispatch

- Work under `Pgnoli/Messages/{Frontend,Backend}` in the matching phase. Follow [Sync](../../../Pgnoli/Messages/Frontend/Query/Sync.cs) for a tag-only command, [Query](../../../Pgnoli/Messages/Frontend/Query/Query.cs) and its codec for a string payload, or [Startup](../../../Pgnoli/Messages/Frontend/Handshake/Startup.cs) for an untagged frame.
- Derive tagged messages from `CodeMessage` and untagged messages from `Message`. Use the supplied `Buffer` in `WritePayload` and `ReadPayload`. [MessageSerializer](../../../Pgnoli/Messages/MessageSerializer.cs) owns the tag, length and end-of-frame check. Encode C strings with `WriteCString` and read them with `ReadStringUntilNullTerminator`. Count encoded bytes for byte lengths.
- For fixed arguments, return a fresh message through `Create` and `MessageSerializer.Build`. For optional or repeated fields, snapshot mutable inputs on each builder `Build()`. Preserve existing entry points.
- Wire frontend decoding into `FrontendParser.DecodeFrame` using the single-frame span constructor. For backend decoding, use the internal `BackendParser.Decode` and its context when needed. For a shared tag, check the discriminator before selecting a subtype.

## Prove the contract

Add NUnit cases beside the matching message in `Pgnoli.Testing/Messages`. Use literal hex via `Convert.FromHexString` or an existing `ResourceBytesReader` fixture. Register new text fixtures as embedded resources in `Pgnoli.Testing.csproj`.

1. Assert exact outbound bytes. Parse independent bytes through the correct parser and assert the concrete type and field values. Compare fresh `MessageSerializer.Serialize` output too, since `GetBytes()` can return the original frame.
2. For frontend input, test every incomplete prefix with `TryParse` (false, null message, zero consumed), two concatenated frames, and a complete malformed frame that must throw. For backend input, exercise parser dispatch with the required `IMessageContext`.
3. Exercise applicable edge cases such as non-ASCII text, missing terminators, mismatched counts and unexpected trailing payload. Verify repeated `Read()` calls are stable and later builder mutations leave earlier messages unchanged. Cover new public entry points in `Pgnoli.ConsumerTests`.

Run the new fixture first. These examples exercise existing reference cases from the repository root. Replace the fixture and target framework as appropriate.

```sh
dotnet test Pgnoli.Testing -f net8.0 --filter "FullyQualifiedName~Frontend.Query.QueryTest"
dotnet test Pgnoli.Testing -f net8.0 --filter "FullyQualifiedName~FramingTest|FullyQualifiedName~SnapshotTest"
dotnet test Pgnoli.ConsumerTests -f net8.0 --filter "FullyQualifiedName~StreamingTest|FullyQualifiedName~FactoryTest"
```

## Update the reference

Extend [CompatibilityTest.Frames](../../../Pgnoli.Testing/CompatibilityTest.cs)
with a public construction and independent wire hex. Verify dispatch to the
expected message class and test invalid input separately. For Query, follow the Q fixture
through `FrontendParser.DecodeFrame` to the Frontend Q entry in
[messages.md](../../../docs/messages.md). Add the direction, discriminator,
ordered fields, sequence and public construction. Update authentication variants,
[session examples and diagrams](../../../docs/tutorials.md) when the exchange changes.
The archive supplies the tested bytes and operations.

Run `dotnet test Pgnoli.Testing -f net8.0 --filter FullyQualifiedName~CompatibilityTest`,
then [build an unreleased archive and check snippets and links](../../../CONTRIBUTING.md#verify-protocol-documentation).
Inspect the generated message and authentication rows. Keep generated data
out of commits. Explain briefly if the change has no documentation impact.

Report the direction, wire example, compatibility impact, tests run and any untested paths.

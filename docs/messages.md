# Message catalogue

Use the index to look up a name, direction or code. A frontend message comes
from the client. A backend message comes from the server. For example, C means
Close on input and CommandComplete on output. An R code requires its Int32
authentication subtype. Initial untagged packets use the first four payload
bytes as the discriminator.

{{message-index}}

## Reading a frame

Follow the [framing guide](concepts.md) and the
[PostgreSQL v3 message formats](https://www.postgresql.org/docs/17/protocol-message-formats.html).
Each tagged frame starts with the tag and an Int32 length including itself.
Untagged frames start with the length. Fields below follow the length in wire
order. Integers are big-endian. Strings end in a zero byte and use UTF-8.
Format lists start with an Int16 count followed by that many Int16 codes
(0 text, 1 binary). Zero entries mean text, one applies to all, otherwise
match the number of values. Each hex example is a complete tested frame.

{{message:Frontend 04D2162E CancelRequest Startup}}

Request cancellation on a separate connection using the process ID and key
from BackendKeyData. The host decides whether to cancel the query.

**Payload**  No tag. Int32 request code 80877102, Int32 process ID, then
the entire opaque key. Protocol 3.0 uses four bytes (total length 16).
Protocol 3.2 allows 4 to 256 bytes. For example, the complete frame
`0000001104D2162E000000010102030405` carries a five-byte key.
Use `CancelRequest.Create(processId, payload.GetSecretKeyBytes())` to
forward a BackendKeyData payload key.

Build with `CancelRequest.Create(1, 2)` and serialize with `GetBytes()`.

{{message:Frontend 04D2162F SslRequest Startup}}

Ask about TLS before Startup. The host replies with a single S or N byte.

**Payload**  No tag. Int32 request code 80877103. Total length 8.

Build with `SslRequest.Create()` and serialize with `GetBytes()`.
See the [startup exchange](tutorials.md#startup-and-authentication).

{{message:Frontend 04D21630 GSSENCRequest Startup}}

Ask about GSSAPI encryption before Startup. The host handles the reply and transport.

**Payload**  No tag. Int32 request code 80877104. Total length 8.

Build with `GSSENCRequest.Create()` and serialize with `GetBytes()`.

{{message:Frontend 00030000 Startup Startup}}

Request a session before authentication. The state machine negotiates the version and the host checks user and database.

**Payload**  No tag. Int16 major then minor, repeated key and value strings, final zero. Example user u, database d.

Build with `Startup.Message("u", "d").Build()` and serialize with `GetBytes()`.
See the [startup exchange](tutorials.md#startup-and-authentication).

{{message:Backend v NegotiateProtocolVersion Startup}}

Tell the client which protocol version the server supports and which startup
options it did not recognize.

**Payload**  Int32 supported version (0x00030000 for 3.0), Int32 option count,
then one string per unrecognized option in wire order.

Build with `NegotiateProtocolVersion.Message(0x00030000).WithOption("_pq_.x").Build()`
and serialize with `GetBytes()`.

{{message:Backend S ParameterStatus Startup}}

Report a setting after authentication or when it changes. Repeat for further settings.

**Payload**  Name string then value string. The example announces client_encoding UTF8.

Build with `ParameterStatus.ClientEncoding("UTF8").Build()` and serialize with `GetBytes()`.
See the [startup exchange](tutorials.md#startup-and-authentication).

{{message:Backend K BackendKeyData Startup}}

Supply cancellation identity before the first ReadyForQuery. Example values are placeholders. The host owns cancellation handling.

**Payload**  Int32 process ID then a four-byte key in protocol 3.0 or
4 to 256 bytes in protocol 3.2. The remaining frame length gives the key
size. For example, `4B0000000D000000010102030405` carries a five-byte
key. Use `BackendKeyData.Create(processId, keyBytes)` for byte keys.
Never log live keys.

Build with `BackendKeyData.Create(1, 2)` and serialize with `GetBytes()`.
See the [startup exchange](tutorials.md#startup-and-authentication).

{{message:Backend Z ReadyForQuery Startup}}

Signal readiness after startup, a simple query cycle or Sync.

**Payload**  One ASCII transaction status byte. I is idle, T is in a transaction, E is in a failed transaction.

Build with `ReadyForQuery.Create('I')` and serialize with `GetBytes()`.
See the [startup exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/0 Ok Authentication}}

Confirm successful authentication before reporting settings.

**Payload**  Int32 subtype 0. No trailing data.

Build with `Ok.Create()` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/3 CleartextPassword Authentication}}

Request a Password response during login. Use a protected transport and verify credentials in the host.

**Payload**  Int32 subtype 3. No trailing data.

Build with `CleartextPassword.Create()` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/5 MD5Password Authentication}}

Represent a legacy challenge before Password. The sample salt is for wire inspection only.

**Payload**  Int32 subtype 5 followed by four salt bytes.

Build with `MD5Password.Create(new byte[] { 1, 2, 3, 4 })` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/2 KerberosV5 Authentication}}

Request Kerberos V5 during login.

**Payload**  Int32 subtype 2.

Build with `KerberosV5.Create()` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/7 GSS Authentication}}

Start a GSS exchange.

**Payload**  Int32 subtype 7.

Build with `GSS.Create()` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/8 GSSContinue Authentication}}

Continue the GSS or SSPI exchange.

**Payload**  Int32 subtype 8, then opaque bytes.

Build with `GSSContinue.Create(new byte[] { 0, 255 })` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/9 SSPI Authentication}}

Request SSPI authentication.

**Payload**  Int32 subtype 9.

Build with `SSPI.Create()` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/10 SASL Authentication}}

Offer mechanisms before SASLInitialResponse.

**Payload**  Int32 subtype 10, one or more terminated names and an extra zero byte.

Build with `SASL.Create("X", "Y")` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/11 SASLContinue Authentication}}

Request the next SASLResponse.

**Payload**  Int32 subtype 11, then opaque bytes.

Build with `SASLContinue.Create(new byte[] { 0, 255 })` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Backend R/12 SASLFinal Authentication}}

Send final server data before Ok.

**Payload**  Int32 subtype 12, then opaque bytes.

Build with `SASLFinal.Create(new byte[] { 0, 255 })` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Frontend p GSSResponse Authentication}}

Reply to GSS, GSSContinue or SSPI. Set `FrontendParser.ExpectedResponse` to `AuthenticationResponse.GSSResponse`.

**Payload**  Opaque bytes.

Build with `GSSResponse.Create(new byte[] { 0, 255 })` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Frontend p SASLInitialResponse Authentication}}

Select an offered mechanism. Set `FrontendParser.ExpectedResponse` to `AuthenticationResponse.SASLInitialResponse`.

**Payload**  Terminated mechanism, Int32 byte count (−1 for absent) and optional bytes.

Build with `SASLInitialResponse.Create("X", new byte[] { 0, 255 })` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Frontend p SASLResponse Authentication}}

Reply to SASLContinue. Set `FrontendParser.ExpectedResponse` to `AuthenticationResponse.SASLResponse`.

**Payload**  Opaque bytes.

Build with `SASLResponse.Create(new byte[] { 0, 255 })` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Frontend p Password Authentication}}

Respond to a password challenge before Ok. Interpret the payload according to the outstanding challenge.

**Payload**  One password string. The example uses dummy data. This reader expects a terminated string.

Build with `Password.Create("x")` and serialize with `GetBytes()`.
See the [authentication exchange](tutorials.md#startup-and-authentication).

{{message:Frontend Q Query Simple query}}

Start a simple exchange while ready. A result-bearing command returns a description, rows and completion before readiness.

**Payload**  One query string. The example contains nine SQL bytes plus a terminator.

Build with `Query.Create("SELECT 42")` and serialize with `GetBytes()`.
See the [simple query exchange](queries.md#simple-queries).

{{message:Backend I EmptyQueryResponse Simple query}}

Answer an empty query. For a simple query, send ReadyForQuery next. An empty result set from a SELECT still uses CommandComplete.

**Payload**  No payload. Length 4.

Build with `EmptyQueryResponse.Create()` and serialize with `GetBytes()`.
See the [simple query exchange](queries.md#simple-queries).

{{message:Frontend P Parse Extended query}}

Define a prepared statement before binding it. An empty name selects the unnamed statement.

**Payload**  Statement name, SQL string, unsigned 16-bit count of supplied type
OIDs, then the Int32 OIDs. A zero OID requests inference. The builder accepts
up to 65,535 type hints and rejects the next one without changing the statement.

Build with `Parse.Sql("SELECT $1").WithParameterType(23).Build()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Backend 1 ParseComplete Extended query}}

Acknowledge a successful Parse before processing Bind.

**Payload**  No payload. Length 4.

Build with `ParseComplete.Create()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Frontend B Bind Extended query}}

Create a portal from an existing statement before Describe or Execute. The example binds text 42.

**Payload**  Destination and source strings, counted parameter formats, Int16 value count, each Int32 length and value, then counted result formats. A -1 length denotes NULL.

Build with `Bind.UnnamedPortal.WithParameter(EncodingFormat.Text, new byte[] { 52, 50 }).Build()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Backend 2 BindComplete Extended query}}

Acknowledge successful portal creation before Describe or Execute.

**Payload**  No payload. Length 4.

Build with `BindComplete.Create()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Frontend D Describe Extended query}}

Ask for a prepared statement or portal schema before execution.

**Payload**  ASCII S (statement) or P (portal), then name string. Empty selects the unnamed object.

Build with `Describe.UnnamedPortal.Build()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Backend t ParameterDescription Extended query}}

Answer a statement Describe before the result metadata. Portal Describe skips this response.

**Payload**  Unsigned 16-bit count followed by that many Int32 parameter OIDs. The example names int4.

Build with `new ParameterDescription.ParameterDescriptionBuilder().With(23).Build()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Backend n NoData Extended query}}

Answer Describe when the statement or portal has no result columns. For a statement, send ParameterDescription first.

**Payload**  No payload. Length 4.

Build with `NoData.Create()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Frontend E Execute Extended query}}

Run the bound portal after Bind. A positive row limit can suspend execution.

**Payload**  Portal name string and Int32 maximum rows. Zero requests all rows.

Build with `Execute.Create("", 0)` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Backend s PortalSuspended Extended query}}

Pause a limited Execute with more rows pending. Keep the portal open for another Execute. Send CommandComplete only on completion.

**Payload**  No payload. Length 4.

Build with `PortalSuspended.Create()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Frontend C Close Extended query}}

Release a portal or statement while processing an extended exchange.

**Payload**  ASCII S for statement or P for portal then name string. Empty identifies the unnamed object.

Build with `Close.UnnamedPortal.Build()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Backend 3 CloseComplete Extended query}}

Acknowledge successful Close. Wait for Sync before returning readiness.

**Payload**  No payload. Length 4.

Build with `CloseComplete.Create()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Frontend H Flush Extended query}}

Ask the server to flush pending output. The host drains its write buffer without sending ReadyForQuery or ending the cycle.

**Payload**  No payload. Length 4.

Build with `Flush.Create()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Frontend S Sync Extended query}}

Finish an extended cycle. Recover from an extended error by discarding commands through Sync, then report readiness.

**Payload**  No payload. Length 4.

Build with `Sync.Create()` and serialize with `GetBytes()`.
See the [extended query exchange](queries.md#prepared-statements).

{{message:Backend T RowDescription Results}}

Describe columns before simple rows or in response to Describe. Retain the ordered schema for DataRow.

**Payload**  Int16 count. Per field, name string, Int32 table OID, Int16 attribute, Int32 type OID, Int16 size, Int32 modifier, Int16 format.

Build with `RowDescription.Message.With<int>("n", EncodingFormat.Text).Build()` and serialize with `GetBytes()`.
See the [results exchange](results.md).

{{message:Backend D DataRow Results}}

Send one tuple per row before CommandComplete. Decode with rows.Read(bytes) on a DataRowSerializer configured for the same ordered fields and settings.

**Payload**  Int16 count then each Int32 byte length and payload. NULL uses -1 without bytes. Empty uses 0. The sample has text 42.

Build with `rows.Build(42)` and serialize with `GetBytes()`.
See the [results exchange](results.md).

{{message:Backend C CommandComplete Results}}

Finish a successful command after its rows. In extended flow wait for Sync before signaling readiness.

**Payload**  One tag string. Use `CommandComplete.Create("BEGIN")` or
`CommandComplete.Create("CREATE TABLE")` for commands without a row count.
The older call `Create("BEGIN", 0)` also emits just BEGIN. Counted commands
retain their count, including SELECT 0 and INSERT 0 1. Use
`Payload.AffectedRows` to distinguish a missing count from zero or to read
an unsigned 64-bit count. The legacy `RowCount` returns zero for a missing
count and throws on overflow.

Build with `CommandComplete.Select(1).Build()` and serialize with `GetBytes()`.
See the [results exchange](results.md).

{{message:Backend E ErrorResponse Errors}}

Report failure in place of completion. The dispatcher flushes the error immediately.
For simple queries it includes readiness. For extended queries it discards
work until Sync and then reports the current transaction state.

**Payload**  Each field has a one-byte key and string. S severity, C SQLSTATE,
M message, optional extra fields, final zero. The writer emits uppercase severity
names such as ERROR. The reader accepts older mixed-case spellings and uses the
invariant V field when available. Translated S text is retained in
`Payload.LocalizedSeverity`.

Build with `ErrorResponse.Error("0A000", "x").Build()` and serialize with `GetBytes()`.
See the [errors exchange](queries.md#simple-queries).

{{message:Frontend X Terminate Termination}}

End the session. Release host state and close the connection without a reply.

**Payload**  No payload. Length 4.

Build with `Terminate.Create()` and serialize with `GetBytes()`.
See the [termination exchange](tutorials.md#startup-and-authentication).

## COPY exchanges

{{message:Backend G CopyInResponse COPY}}

Start an import with `CopyInResponse.Create(format)`. A `CopyFormat` carries
one overall byte, an Int16 column count and one Int16 per column. Zero means
text and one means binary. The same layout applies to all three responses.

{{message:Backend H CopyOutResponse COPY}}

Start an export with `CopyOutResponse.Create(format)` before sending data.

{{message:Backend W CopyBothResponse COPY}}

Start bidirectional transfer with `CopyBothResponse.Create(format)`. Each
side sends its own data and done messages. Replication payloads stay opaque.

{{message:Frontend d CopyData COPY}}

Send any number of opaque bytes with `CopyData.Create(payload)` in
`Pgnoli.Messages.Frontend.Copy`. A chunk can cross row boundaries.

{{message:Frontend c CopyDone COPY}}

Finish client input with `CopyDone.Create()`. The payload is empty.

{{message:Frontend f CopyFail COPY}}

Abort input with `CopyFail.Create(reason)`, a single UTF-8 C string.
The server responds with an error.

{{message:Backend d CopyData COPY}}

Use `CopyData.Create(payload)` in `Pgnoli.Messages.Backend.Copy` for one
opaque payload per frame. Use a frame per row for standard PostgreSQL exports.

{{message:Backend c CopyDone COPY}}

Finish server output with `CopyDone.Create()` (no payload). Follow successful
COPY with CommandComplete carrying the logical row count. ReadyForQuery ends
a simple query or follows Sync in an extended exchange.

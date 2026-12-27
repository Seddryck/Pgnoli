# Driving a connection with ProtocolStateMachine

Use one `Pgnoli.Messages.ProtocolStateMachine` per connection when you want
Pgnoli to decide what may run next. The [Answer tutorial](queries.md)
shows the same responsibilities explicitly with `SessionContext`.
Choose one owner for sequencing. When switching to the machine, remove the
tutorial's calls to `BeginSimpleQuery`, `Prepare`, `BindPortal`, `BeginExecute`,
`SuspendPortal`, `Close`, `ReportExtendedError`, `Sync` and `Ready`.

## Who writes each frame?

1. The connection loop [parses one frame](concepts.md#handle-short-reads)
   and calls `Receive(message)`. Keep pipelined input in order. Resolve a
   dispatched operation before submitting the next frame.
2. The host checks credentials, executes SQL and reports transaction changes
   through `protocol.Session!.ReportTransaction(...)`. The host supplies result
   frames such as descriptions, rows, `CommandComplete` and `EmptyQueryResponse`
   to the writer as they become available.
3. The machine returns a `ProtocolTransition` from each input and outcome.
   The writer sends its `Frames` once in order, including any final error
   before `Terminate`. `Write` and `Ignore` require no further outcome.
   Flush buffered output at readiness, a challenge, a requested flush or
   shutdown. The writer never adds its own error or readiness frame.

## Transition table

| Phase | Input or outcome | Action and next step |
| --- | --- | --- |
| Initial | Optional SslRequest | `NegotiateSsl`. Transport sends the single-byte reply and handles TLS. Call `Succeed()` to wait for Startup. |
| Initial or after SSL | Startup | Create one session and dispatch `Authenticate`. Unsupported settings end the connection with an error. |
| Authenticating | `Challenge(message)`, then Password | Write the challenge. Dispatch `Authenticate` again for each reply. Only the available password challenge types are accepted. |
| Authenticating | `Succeed()` or `AcceptAuthentication(settings)` | Write Ok, any ParameterStatus and BackendKeyData supplied by the host, then ReadyForQuery. |
| Before login | Unexpected Query or other illegal input | Fatal protocol error and termination. Submitting another request while the host still owes an outcome throws `InvalidOperationException`. |
| Ready or extended | Query | `ExecuteQuery` clears unnamed objects. Write results for each statement. Call `Succeed()` once at the end for one ReadyForQuery. |
| Ready or extended | Parse | `ParseStatement`. Call `Prepared(fields, resolvedOids)` or `Succeed()` for no fields. The machine saves the statement and returns ParseComplete. |
| Ready or extended | Bind | `BindParameters`. Validate values, then `Succeed()` saves the portal and returns BindComplete. |
| Ready or extended | Describe | `Describe`. Look up the statement or portal in Session and write [its description](queries.md#prepared-statements). Call `Succeed()`. |
| Ready or extended | Execute | `ExecutePortal`. Resume the host cursor, write rows and completion, then call `Succeed()`. For a limited batch with more rows, call `Suspend()` instead to emit PortalSuspended. Neither path emits readiness. |
| Ready or extended | Close | `Close`. Release host resources, then `Succeed()` closes the object and emits CloseComplete. |
| Ready or extended | Flush | `Flush` delivers pending output and leaves the cycle open. |
| Simple query | `Fail(error)` | Stop remaining statements. Write ErrorResponse and one ReadyForQuery. |
| Extended operation | `Fail(error)` or invalid target | Write one ErrorResponse. Discard subsequent work while Session.AwaitingSync is true. |
| Ready, extended or recovering | Sync | End the cycle and write one ReadyForQuery. Idle releases portals. Explicit transactions retain their status. |
| Query or Execute | `BeginCopy(ProtocolAction.CopyIn)` or `CopyOut` | Hand control to the corresponding stream adapter. |
| COPY | `EndCopy()` or `Fail(error)` | Resume the pending command on success. On abort follow its simple or extended error path. |
| Any live phase | Terminate or disconnect | Terminate releases the session without a reply. Dispose the machine on disconnect and release host cursors and streams. |

A failed login or a fatal or panic error ends the connection without readiness.
For an ordinary extended error the host must report the transaction outcome
before Sync. ReadyForQuery carries `I` for idle, `T` for an active transaction
or `E` for a failed transaction. Sync clears the discard flag. Only the host
can report that a failed transaction has ended.

## Two statements, one ready frame

This in-memory host writes two completions for the first Query. In the
second Query division fails, so the host skips COMMIT. The last two frames
are ErrorResponse and ReadyForQuery with status `E`. The sample uses
`Pgnoli.Messages`, `Pgnoli.Messages.Backend.Query`,
`Pgnoli.Messages.Frontend.Handshake` and `Pgnoli.Messages.Frontend.Query`.

{{sample:protocol}}

## COPY stream boundary

The adapter owns the COPY response, data and done frames. During COPY IN,
the machine ignores Flush and Sync. During COPY OUT, queue incoming commands
until the stream completes. After CopyDone, `EndCopy()` returns the original
execution action. Continue from the current statement without executing it
again. Write the COPY completion, finish any remaining simple statements
and call `Succeed()`. On CopyFail or a stream error call `Fail(error)` directly.

These hooks cover sequencing. [COPY codecs](https://github.com/Seddryck/Pgnoli/issues/35),
[export](https://github.com/Seddryck/Pgnoli/issues/39) and
[import](https://github.com/Seddryck/Pgnoli/issues/63) are separate work.
See [PostgreSQL message flow](https://www.postgresql.org/docs/current/protocol-flow.html)
for the wire exchanges.

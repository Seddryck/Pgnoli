# Driving Answer with ProtocolStateMachine

Try `SELECT 7;` followed by `SELECT 42;` in [Answer](results.md). The first
query fails and the second succeeds. Now try the [bad parameter](queries.md#error-recovery).
Both failures look similar in psql, but only the second must wait for Sync.
So far, your loop has had to remember the difference.

Let's give that job to one `ProtocolStateMachine` per connection. Keep the
same queries, the same table and the same loopback-only trust policy.
Start from the [complete table program](assets/table.cs.txt).

## Replace the connection loop

Replace everything from `if (Receive() is not Startup startup) return;`
up to, but excluding, `bool SendRows` with the following code. Keep
`SendRows`, `Send` and `Receive`. Remove the old `Extended` function at the end.

```csharp
using var protocol = new ProtocolStateMachine();
while (Receive() is { } request)
{
    var step = protocol.Receive(request);
    foreach (var frame in step.Frames) Send(frame);
    if (step.Action == ProtocolAction.Terminate) break;
    if (step.Action is ProtocolAction.Ignore or ProtocolAction.Write or ProtocolAction.Flush)
        continue; // Send writes directly to the network stream.
    if (step.Action == ProtocolAction.NegotiateSsl) break; // Same plaintext demo as before.

    var outcome = Handle(step.Action, request, protocol.Session!);
    foreach (var frame in outcome.Frames) Send(frame);
    if (outcome.Action == ProtocolAction.Terminate) break;
}
```

Look for the missing `AwaitingSync` check. After a failed Bind or Execute,
the machine returns `Ignore` for further work and `Write` with a readiness
frame at Sync. Neither case reaches your query code.

## Tell the machine what happened

Append this function. For a simple query, `SendRows` still writes the
description, rows and completion. Returning `Succeed()` gives the loop
one readiness frame. Returning `Fail(...)` gives it the error and readiness
together. Sending another `session.Ready()` here would duplicate that reply.

```csharp
ProtocolTransition Handle(ProtocolAction action, Message request, SessionContext session)
{
    switch (action)
    {
        case ProtocolAction.Authenticate when request is Startup startup:
            Console.WriteLine($"{startup.Payload.Options["user"]} requested {startup.Payload.Options["database"]}");
            return protocol.AcceptAuthentication(ParameterStatus.ClientEncoding(session.ClientEncoding).Build());

        case ProtocolAction.ExecuteQuery:
            return SendRows(session, (Query)request)
                ? protocol.Succeed()
                : protocol.Fail(ErrorResponse.Error("0A000", "Unknown query").Build());

        case ProtocolAction.ParseStatement when request is Parse parse
            && parse.Payload.Sql.Trim().TrimEnd(';') == "SELECT $1"
            && parse.Payload.ParameterTypes.Count <= 1
            && parse.Payload.ParameterTypes.All(oid => oid is 0 or 23):
            return protocol.Prepared(new[] { FieldDescription.Int("n", EncodingFormat.Text) },
                new[] { 23 });

        case ProtocolAction.BindParameters:
        case ProtocolAction.Close:
            return protocol.Succeed();

        case ProtocolAction.Describe when request is Describe describe
            && describe.Payload.PortalType == PortalType.Portal:
            var portal = session.GetPortal(describe.Payload.Name);
            Send(RowDescription.Using(session.Registry).With(portal.Fields.Single()).Build());
            return protocol.Succeed();

        case ProtocolAction.ExecutePortal:
            var active = session.GetPortal(((Execute)request).Payload.Name);
            var input = active.Binding.Parameters.Single();
            if (input.EncodingFormat != EncodingFormat.Text || input.Value is not byte[] bytes
                || !int.TryParse(System.Text.Encoding.UTF8.GetString(bytes),
                    System.Globalization.CultureInfo.InvariantCulture, out int n))
                return protocol.Fail(ErrorResponse.Error("22023", "Expected a text integer").Build());
            Send(session.UseRows(active.Fields).Build(n));
            Send(CommandComplete.Select(1).Build());
            return protocol.Succeed();

        default:
            return protocol.Fail(ErrorResponse.Error("0A000", "Unsupported request").Build());
    }
}
```

## Check both error paths

Restart Answer and reconnect with the [original psql command](quickstart.md#connecting-with-psql).
Use psql 16 or later. Leave the parameterized SQL lines unterminated.

```sql
SELECT 7;
SELECT 42;
SELECT $1
\bind apple
\g
SELECT $1
\bind 7
\g
SELECT * FROM answers;
```

Expect an error, 42, another error, 7 and all three table rows. In the
extended path, `Succeed()` after Execute leaves the cycle open. The next
Sync makes the connection ready again. The example still assumes the
single-parameter portal exchange from [Processing queries](queries.md).

[Check the complete program](assets/machine.cs.txt) or continue to
[Working with data](types.md).

## Connection reference

The [stream connection loop](design.md#startup-transport) handles transport selection.
In a custom loop handle [GSS encryption and cancellation](tutorials.md#gss-encryption) outside
the machine. Passing either request directly to `Receive` ends the connection
with a protocol error.

### Who writes each frame?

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
   Flush buffered output on errors, at readiness, a challenge, a requested flush or
   shutdown. The writer never adds its own error or readiness frame.

### Transition table

| Phase | Input or outcome | Action and next step |
| --- | --- | --- |
| Initial | Optional SslRequest | `NegotiateSsl`. Transport sends the single-byte reply and handles TLS. Call `Succeed()` to wait for Startup. |
| Initial or after SSL | Startup | Create one session and dispatch `Authenticate`. Unsupported settings end the connection with an error. |
| Authenticating | `Challenge(message)`, then the expected reply | Set `FrontendParser.ExpectedResponse` from `protocol.ExpectedResponse.Value` before reading Password, GSSResponse, SASLInitialResponse or SASLResponse. Dispatch `Authenticate` again for each matching reply. |
| Authenticating | `Succeed()` or `AcceptAuthentication(settings)` | Write Ok, any ParameterStatus and BackendKeyData supplied by the host, then ReadyForQuery. |
| Before login | Unexpected Query or other illegal input | Fatal protocol error and termination. Submitting another request while the host still owes an outcome throws `InvalidOperationException`. |
| Ready or extended | Query | `ExecuteQuery` clears unnamed objects. Write results for each statement. Call `Succeed()` once at the end for one ReadyForQuery. |
| Ready or extended | Parse | `ParseStatement`. Call `Prepared(fields, resolvedOids)` or `Succeed()` for no fields. The machine saves the statement and returns ParseComplete. |
| Ready or extended | Bind | `BindParameters`. Validate values, then `Succeed()` saves the portal and returns BindComplete. |
| Ready or extended | Describe | `Describe`. Look up the statement or portal in Session and write [its description](queries.md#prepared-statements). Call `Succeed()`. |
| Ready or extended | Execute | `ExecutePortal`. Resume the host cursor, write rows and completion, then call `Succeed()`. For a limited batch with more rows, call `Suspend()` instead to emit PortalSuspended. Neither path emits readiness. |
| Ready or extended | Close | `Close`. Release host resources, then `Succeed()` closes the object and emits CloseComplete. |
| Ready or extended | Flush | `Flush` delivers pending output and leaves the cycle open. |
| Simple query | Nonfatal `Fail(error)` | Stop remaining statements. Write ErrorResponse and one ReadyForQuery. |
| Extended operation | Nonfatal `Fail(error)` or invalid target | Write one ErrorResponse. Discard subsequent work while Session.AwaitingSync is true. |
| Ready, extended or recovering | Sync | End the cycle and write one ReadyForQuery. Idle releases portals. Explicit transactions retain their status. |
| Query or Execute | `BeginCopy(ProtocolAction.CopyIn)` or `CopyOut` | Hand control to the corresponding stream adapter. |
| COPY | `EndCopy()` or `Fail(error)` | Resume the pending command on success. On abort follow its simple or extended error path. |
| Pending operation | Fatal or panic `Fail(error)` | Write the error and terminate. |
| Any live phase | Terminate or disconnect | Terminate releases the session without a reply. Dispose the machine on disconnect and release host cursors and streams. |

A failed login or a fatal or panic error ends the connection without readiness.
For an ordinary extended error the host must report the transaction outcome
before Sync. ReadyForQuery carries `I` for idle, `T` for an active transaction
or `E` for a failed transaction. Sync clears the discard flag. Only the host
can report that a failed transaction has ended.

### Pipelined extended queries

A client can queue several Parse, Bind and Execute sequences before Sync.
The dispatcher processes them in order. A Flush makes buffered output
readable without ending the group. Each Sync produces one ReadyForQuery.

For example, queue A, B and C, then Sync, D and another Sync in one write.
If B fails, the dispatcher flushes A's results and B's ErrorResponse.
It skips C and sends readiness at the first Sync. D can then run and
the second Sync reports readiness again. In an explicit transaction, a
failed status persists across Sync until the host reports rollback.

### Two statements, one ready frame

This in-memory host writes two completions for the first Query. In the
second Query division fails, so the host skips COMMIT. The last two frames
are ErrorResponse and ReadyForQuery with status `E`. The sample uses
`Pgnoli.Messages`, `Pgnoli.Messages.Backend.Query`,
`Pgnoli.Messages.Frontend.Handshake` and `Pgnoli.Messages.Frontend.Query`.

{{sample:protocol}}

### COPY stream boundary

The adapter owns the COPY response, data and done frames. During COPY IN,
the machine ignores Flush and Sync. During COPY OUT, queue incoming commands
until the stream completes. After CopyDone, `EndCopy()` returns the original
execution action. Continue from the current statement without executing it
again. Write the COPY completion, finish any remaining simple statements
and call `Succeed()`. On CopyFail or a stream error call `Fail(error)` directly.

The frontend and backend parsers both decode CopyData and CopyDone.
The adapter handles client data, done and failure before ordinary dispatch.
See [PostgreSQL message flow](https://www.postgresql.org/docs/current/protocol-flow.html)
for the wire exchanges.

## Optional handlers

Use one `Pgnoli.Handlers.MessageDispatcher` per connection. For example, to replace
only simple execution, derive `BeginHandler` from `SimpleQueryHandler` and override
`ExecuteAsync`. Construct `new MessageDispatcher(output, authentication: login, simple: new BeginHandler())`.
The [in-memory example](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.ConsumerTests/DispatcherTest.cs)
uses a test-only trust policy. Keep your existing authentication handler in production.
The dispatcher and all four handlers ship in Pgnoli.

1. Supply an `IMessageOutput` that writes each message and flushes on request.
   Await `DispatchAsync` before parsing the next frame. Stop on `ProtocolAction.Terminate`.
   The dispatcher flushes challenges, readiness, errors and explicit Flush requests.
   On a hook or output exception, close the connection. Some bytes may already have been sent.
2. Override `StartupHandler.StartAsync` for startup policy. Handle SSL in the transport
   or implement `NegotiateSslAsync` to send the raw response and finish negotiation.
   `AuthenticationHandler.AuthenticateAsync` receives Startup and each reply.
   Return Reject, Challenge, Accept or AcceptSasl. The default rejects every login.
   Before reading each frame set `parser.ExpectedResponse = dispatcher.ExpectedResponse ?? AuthenticationResponse.Password`.
   AcceptSasl sends SASLFinal before Ok. Supply any ParameterStatus or BackendKeyData as settings.
3. Return `QueryResult.Complete` with rows and command tags, or `QueryResult.Fail`
   with the error and any preceding results. Report transaction changes on the supplied
   session. The dispatcher supplies readiness and extended completions. Override
   `ExtendedQueryHandler.PrepareAsync` to describe results and resolve parameter OIDs.
   Bind and Close hooks may reject the operation. Default Describe uses the session schema.
   For a limited Execute, retain your cursor by portal and return `QueryResult.Suspend`
   with the rows so far. The next Execute uses the same portal. Recovery skips work until Sync.
4. Return `QueryResult.CopyIn()` or `CopyOut()` to hand the stream to your adapter.
   The adapter owns COPY frames and payload transfer. After streaming, call
   `EndCopyAsync` once with the final command result or failure. A simple query
   receives readiness immediately. An extended exchange waits for Sync.
   For [streaming imports](design.md#streaming-copy-from-stdin), return
   `CopyInStream.Import` with the connection reader.
   For [chunked exports](design.md#chunked-copy-to-stdout), return
   `CopyOutStream.Export` instead. It handles the handoff and completion.

To bypass these hooks, use the [connection loop](#replace-the-connection-loop)
above with `ProtocolStateMachine`, or drive the parsers and serializers directly.

### Streaming query handlers

Return `QueryResult.Stream(async (output, ct) => { ... })` from either execution
hook. Await each `output.WriteAsync(frame, ct)` before producing the next row.
For Query, stream descriptions, rows and completed statements. For Execute,
stream only rows using the bound portal fields. Return the command tag in
`QueryResult.Complete(tag)` or suspend with `QueryResult.Suspend()`. Return
`QueryResult.Fail(error)` for a recoverable failure even after partial output.
The dispatcher delivers the error once and applies the usual readiness rules.
Keep output inside the callback and let cancellation and transport exceptions propagate.

For the optional server writer see [Writing results with Pgnoli.Server](design.md#writing-results-with-pgnoliserver).

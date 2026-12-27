# Establishing a connection

Before you typed anything, `psql` had already told Answer who it wanted to
connect as. Let's make that visible.

## Startup and authentication

Add this line immediately after the `Startup` check in `Program.cs`.

```csharp
Console.WriteLine($"{startup.Payload.Options["user"]} requested {startup.Payload.Options["database"]}");
```

Restart [Answer](quickstart.md) and reconnect with the same command.
The server prints `demo requested answer`. These are names supplied by the
client. They establish what the client wants, without proving its identity.

{{sequence:Startup Ok ParameterStatus ReadyForQuery}}

For a multi-step exchange the host chooses a mechanism and checks every reply.
Set `FrontendParser.ExpectedResponse` before parsing tag `p`. Use
`AuthenticationResponse.SASLInitialResponse` after SASL and
`AuthenticationResponse.SASLResponse` after SASLContinue. GSS and SSPI use
`GSSResponse`. Password remains the default. Pgnoli preserves opaque bytes
and unknown mechanism names for the host to evaluate.

{{sequence:Startup SASL SASLInitialResponse SASLContinue SASLResponse SASLFinal Ok ReadyForQuery}}

## SSL negotiation

The example disables SSL. With traditional SSL negotiation, a client first
sends an untagged `SslRequest`. The host can reply with the single byte `S`
and complete a TLS handshake before reading Startup. If policy permits
plaintext it can reply `N` and wait for Startup. Neither reply has a message
length. Answer currently closes if the first packet is an SSL request.

## GSS encryption

Try changing `gssencmode=disable` to `gssencmode=prefer` in the connection
command. A client with GSSAPI credentials may ask for encryption before
Startup. Answer's first check accepts only Startup, so that request closes
the connection. Restore both original connection options for the exercises.

A host that receives `GSSENCRequest` can reply with the single byte `N` and
read the next request, which could be an SSL request. Reply with `G` only
when the transport can complete the GSSAPI handshake. Handle this exchange
before calling [ProtocolStateMachine.Receive](protocol.md).

## Protocol version negotiation

Pass a policy to each state machine or dispatcher. By default the server
accepts 3.0 and negotiates newer 3.x clients down to 3.0. With
`ProtocolVersions.Both`, clients requesting 3.2 or higher within 3.x get
3.2. A 3.1 request falls back to 3.0 because 3.1 is reserved. With
`ProtocolVersions.V3_2`, requests below 3.2 fail. Every policy rejects
a different major version.

See the [tested policy example](design.md#cancellation-and-protocol-negotiation).

The state machine handles version selection. When driving it directly, send
its negotiation frame before handling the authentication action.
Suppose a client requests a newer 3.x minor version and sends an unknown
protocol option named `_pq_.example`. A host willing to continue with 3.0
can send `NegotiateProtocolVersion.Message(0x00030000).WithOption("_pq_.example").Build()`
before authentication. Include only unrecognized protocol options. If the
host cannot continue, send a fatal error and close. Answer assumes 3.0
throughout this guide.

## Authentication

`Ok.Create()` means the host has accepted the peer. Answer uses local trust
for the exercise. A password-based host first establishes a protected
connection, sends a challenge and verifies the response before sending Ok.

{{sequence:Startup CleartextPassword:over-TLS Password Ok ParameterStatus ReadyForQuery}}

Pgnoli represents these messages. Your authentication service must make
the decision. On failure, return a fatal error and close the connection.
Never log the password payload.

## Session parameters

Create one `SessionContext` per connection. It keeps the initial options,
prepared statements, portals and row settings together. Dispose it when the
client leaves. For this example the context selects UTF8, and
`ParameterStatus.ClientEncoding` tells the client which encoding to use.

Report each additional setting your host actually supports. For example,
after changing DateStyle, call `session.SetDateStyle` before selecting the
next row serializer. Previously selected serializers retain their settings.

## Cancelling a running query

Imagine that `SELECT 42` takes a minute. When you press Ctrl+C in `psql`,
the original connection may still be busy. To support cancellation, send
`BackendKeyData` during login before readiness and keep its process ID and
secret key with the running session. Answer accepts just one connection
and omits this step.

For a multi-connection host, [configure the shared cancellation registry](design.md#cancellation-and-protocol-negotiation).
A cancellation arrives as a `CancelRequest` on a **second connection**.
Intercept it before the Startup check or the state machine. Match both
values, signal the running command if they match and close the second
connection without a reply. The original connection carries the query
outcome. Keep the key out of logs. See [key sizes for 3.0 and 3.2](design.md#cancellation-and-protocol-negotiation).

## Ready for queries

`session.Ready()` reports the transaction state known to the host.

| Byte | Meaning | When to call `ReportTransaction` |
| --- | --- | --- |
| `I` | Idle | After commit or rollback |
| `T` | In a transaction | After a successful BEGIN |
| `E` | Failed transaction | After a failure that aborts the transaction |

Answer starts idle and never opens a transaction. A host that supports
transactions must update this state as commands run. Synchronizing a client
after an error does not roll back a failed transaction.

Next, [let the client choose the answer](queries.md).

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

## SSL negotiation

The example disables SSL. With traditional SSL negotiation, a client first
sends an untagged `SslRequest`. The host can reply with the single byte `S`
and complete a TLS handshake before reading Startup. If policy permits
plaintext it can reply `N` and wait for Startup. Neither reply has a message
length. Answer currently closes if the first packet is an SSL request.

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

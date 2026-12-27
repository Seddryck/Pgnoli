# Processing queries

Answer knows the number 42. What if the client wants 7 instead?
Keep the existing `Simple` function and add a second path for `SELECT $1`.
The SQL and the number now arrive in separate messages.

This tutorial manages sequencing by hand. After [adding a table](results.md),
you'll [delegate sequencing to ProtocolStateMachine](protocol.md).

## Simple queries

A `Query` carries the entire SQL string. Answer calls `BeginSimpleQuery()`
to clear the unnamed statement and portal, then compares the string with
`SELECT 42`. It sends a result or an error and finishes with `ReadyForQuery`.

{{sequence:Query ErrorResponse ReadyForQuery}}

A real engine also handles empty SQL (`EmptyQueryResponse`) and multiple
commands per string. Answer deliberately recognizes just the examples.

## Prepared statements

In the extended protocol, `Parse` gives a name to a query and its parameter
types. Our one supported statement returns the same integer it receives.
That lets us infer PostgreSQL type `int4` (OID 23) even if the client omits
the type.

Replace the entire `while` loop in [Program.cs](quickstart.md) with this
loop. Append the `Extended` function below before running the program.

```csharp
while (Receive() is { } request && request is not Terminate)
{
    if (session.AwaitingSync && request is not Sync) continue;
    if (request is Query query)
        Simple(query);
    else
        Extended(request);
}
```

## Binding parameters

`Bind` combines the statement with parameter values and requested result
formats. PostgreSQL calls this bound execution a **portal**. A statement
can have several portals. Each has its own values.

For this exercise, accept a single text integer. The client can independently
ask for the result in text or binary. `Describe` tells the client which
columns the portal will return.

```csharp
void Extended(Message request)
{
    switch (request)
    {
        case Parse parse when parse.Payload.Sql.Trim().TrimEnd(';') == "SELECT $1"
            && parse.Payload.ParameterTypes.Count <= 1
            && parse.Payload.ParameterTypes.All(oid => oid is 0 or 23):
            session.Prepare(parse, new[] { FieldDescription.Int("n", EncodingFormat.Text) },
                new[] { 23 });
            Send(ParseComplete.Create());
            break;

        case Bind bind:
            session.BindPortal(bind);
            Send(BindComplete.Create());
            break;

        case Describe describe when describe.Payload.PortalType == PortalType.Portal:
            var portal = session.GetPortal(describe.Payload.Name);
            Send(RowDescription.Using(session.Registry).With(portal.Fields.Single()).Build());
            break;

        case Execute execute:
            var active = session.BeginExecute(execute.Payload.Name);
            var input = active.Binding.Parameters.Single();
            if (input.EncodingFormat != EncodingFormat.Text || input.Value is not byte[] bytes
                || !int.TryParse(System.Text.Encoding.UTF8.GetString(bytes),
                    System.Globalization.CultureInfo.InvariantCulture, out int n))
            {
                Send(ErrorResponse.Error("22023", "Expected a text integer").Build());
                session.ReportExtendedError();
                break;
            }
            Send(session.UseRows(active.Fields).Build(n));
            Send(CommandComplete.Select(1).Build());
            break;

        case Flush:
            break; // Send writes directly to the network stream.

        case Sync:
            session.Sync();
            Send(session.Ready());
            break;

        default:
            Send(ErrorResponse.Error("0A000", "Unsupported extended request").Build());
            session.ReportExtendedError();
            break;
    }
}
```

## Executing statements

Restart Answer. In `psql` 16 or later, enter the following three lines.
Leave the semicolon off the SQL line so that `psql` waits for the parameter.

```sql
SELECT $1
\bind 7
\g
```

The result is one column `n` with value `7`. Try again with `-12`.
`BeginExecute` selects the portal. The server reads its value and uses
the portal's fields to encode the answer.

{{sequence:Parse ParseComplete Bind BindComplete Describe:portal RowDescription Execute DataRow CommandComplete Sync ReadyForQuery}}

This example assumes a valid, ordered exchange with an unnamed statement
and portal. Other clients may describe the statement first. In that case,
send `ParameterDescription` before `RowDescription` or `NoData`. A general
server must also handle unknown names, invalid parameter counts and Close.
For a row limit, retain a cursor and send `PortalSuspended` if rows remain.

## Synchronization

`CommandComplete` ends the execution. `Sync` ends the extended query cycle.
When idle, `session.Sync()` releases portals. The prepared statement can
still be used by a later Bind. `Flush` only asks the server to deliver
pending output.

## Error recovery

Repeat the three lines with `\bind apple`. Answer sends an error when it
tries to read the number. Now run `SELECT 42;`. It should still succeed.

{{sequence:Execute ErrorResponse Sync ReadyForQuery}}

`ReportExtendedError()` sets `AwaitingSync`. The loop discards pending
requests until Sync, so it cannot accidentally execute the rest of a failed
batch. The host tracks transaction failure separately.

[Check your complete Program.cs](assets/parameter.cs.txt).

Next, [replace the single row with a table](results.md).

# Examples

Each row starts from the same [Answer project](quickstart.md). Restart
`dotnet run` and reconnect after editing `Program.cs`. The first three
examples work together in one file. The fourth keeps all three queries.

| Try this | Change in Answer | Expected result |
| --- | --- | --- |
| [A static query server](quickstart.md) | Start with the complete program | `SELECT 42;` returns one integer |
| [An in-memory data source](results.md) | Replace `Simple` and add `SendRows` | `SELECT * FROM answers;` returns three rows |
| [A parameterized query](queries.md) | Replace the receive loop and add `Extended` | `SELECT $1` with `\bind 7` returns 7 |
| [A state machine](protocol.md) | Replace the loop and the request handlers | The same queries work after either error path |
| [A custom data type](extensions.md#a-private-binary-type) | Run the standalone product code example in a separate console project | A four-byte product code with value 42 |

## Complete programs

Copy one of these files into `Program.cs`. Each includes the server and
all the changes through that step.

1. [Answer with 42](assets/static.cs.txt)
2. [Add startup logging and parameters](assets/parameter.cs.txt)
3. [Serve the table as well as both earlier queries](assets/table.cs.txt)
4. [Run all three queries with ProtocolStateMachine](assets/machine.cs.txt)

## Check both query paths

With the table or state machine program running, run this script in the same `psql` session
(version 16 or later).

```sql
SELECT 42;
SELECT $1
\bind 7
\g
SELECT * FROM answers;
SELECT 7;
SELECT 42;
```

You should see 42, then 7, then the table. The fourth command fails because
the simple query path only recognizes two SQL strings. The last one
succeeds, showing that the connection survived the error.

## Explore the bytes

For a closer look without a network connection, run the standalone examples
for [mixed formats](types.md#encode-and-read-a-mixed-row),
[split frames](concepts.md#handle-short-reads) and
[a custom message](extensions.md#a-private-message).

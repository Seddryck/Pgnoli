# Returning results

Let's give Answer a small in-memory table. One row has a label, one is
missing a label and one has an empty label. We want clients to tell all
three apart.

## Describing a result set

In [Answer](quickstart.md), replace `Simple` with these two functions. Keep
the [extended query loop](queries.md) if you added it. Both paths use the
same connection.

```csharp
void Simple(Query query)
{
    session.BeginSimpleQuery();
    if (!SendRows(session, query))
        Send(ErrorResponse.Error("0A000", "Unknown query").Build());
    Send(session.Ready());
}

bool SendRows(SessionContext session, Query query)
{
    switch (query.Payload.Sql.Trim().TrimEnd(';'))
    {
        case "SELECT 42":
            var single = RowDescription.Message.With<int>("n", EncodingFormat.Text).Build();
            Send(single);
            Send(session.UseRows(single.Payload.Fields).Build(42));
            Send(CommandComplete.Select(1).Build());
            return true;

        case "SELECT * FROM answers":
            string?[] labels = { "answer", null, "" };
            var schema = RowDescription.Message
                .With<int>("n", EncodingFormat.Text)
                .With<string>("label", EncodingFormat.Text).Build();
            var rows = session.UseRows(schema.Payload.Fields);
            Send(schema);
            for (int i = 0; i < labels.Length; i++)
                Send(rows.Build(42 + i, labels[i]));
            Send(CommandComplete.Select(labels.Length).Build());
            return true;

        default:
            return false;
    }
}
```

## Constructing rows

Restart Answer and reconnect. Tell `psql` how to display a missing value,
then request all three rows.

```sql
\pset null '(missing)'
SELECT * FROM answers;
```

```text
 n  |   label
----+-----------
 42 | answer
 43 | (missing)
 44 |
(3 rows)
```

The two `With` calls define the column order. Each `Build` supplies an
integer followed by a label in that same order. Select the serializer once
outside the loop. Each row uses the same description.

{{sequence:Query RowDescription DataRow:42 DataRow:43 DataRow:44 CommandComplete ReadyForQuery}}

## Handling NULL values

For 43 the label is absent. Its length on the wire is -1. For 44 the label
is present with zero bytes. Changing the display in `psql` makes this
difference visible without changing the data.

## Completing a command

`CommandComplete.Select(3)` reports how many rows the server actually sent.
Try replacing the labels with `Array.Empty<string?>()`. The client still
gets two column headings and a completion count of zero. Restore the labels
before continuing.

## Reporting errors and notices

Answer uses SQLSTATE `0A000` for an unsupported command. A simple query
error ends that command and is followed by ReadyForQuery. A notice is
informational and leaves the command running. Answer has no notice writer,
so it keeps diagnostic messages in the server console.

[Check your complete Program.cs](assets/table.cs.txt).

Next, [let Pgnoli drive the connection](protocol.md).

# Getting started

Build **Answer**, a server that accepts one local connection and understands
one command, `SELECT 42;`. You need the .NET 8 SDK and the PostgreSQL
command-line client `psql`. You can leave PostgreSQL itself stopped.

> [!IMPORTANT]
> Use a trusted development machine. Answer listens on IPv4 loopback, accepts
> any local peer without a password and sends unencrypted data. Keep it on
> loopback and use only the sample data.

## Your first PostgreSQL-compatible server

Open a terminal and create a project.

```sh
dotnet new console -n Answer -f net8.0
cd Answer
dotnet add package Pgnoli
```

Replace `Program.cs` with the following code. Start by reading `Simple`.
It describes one column named `n` and sends one row. The two helpers at
the end take care of moving messages across the socket.

```csharp
using System.Net;
using System.Net.Sockets;
using Pgnoli.Messages;
using Pgnoli.Messages.Backend.Authentication;
using Pgnoli.Messages.Backend.Handshake;
using Pgnoli.Messages.Backend.Query;
using Pgnoli.Messages.Frontend;
using Pgnoli.Messages.Frontend.Handshake;
using Pgnoli.Messages.Frontend.Query;

using var listener = new TcpListener(IPAddress.Loopback, 55432);
listener.Start();
Console.WriteLine($"Listening on {listener.LocalEndpoint}");
using var client = listener.AcceptTcpClient();
using var stream = client.GetStream();
var parser = new FrontendParser();
var buffer = new byte[65536];
int pending = 0;

if (Receive() is not Startup startup) return;
using var session = new SessionContext(startup);
Send(Ok.Create());
Send(ParameterStatus.ClientEncoding(session.ClientEncoding).Build());
Send(session.Ready());

while (Receive() is { } request && request is not Terminate)
{
    if (request is Query query)
        Simple(query);
    else
        break;
}

void Simple(Query query)
{
    session.BeginSimpleQuery();
    if (query.Payload.Sql.Trim().TrimEnd(';') == "SELECT 42")
    {
        var schema = RowDescription.Message.With<int>("n", EncodingFormat.Text).Build();
        var rows = session.UseRows(schema.Payload.Fields);
        Send(schema);
        Send(rows.Build(42));
        Send(CommandComplete.Select(1).Build());
    }
    else
        Send(ErrorResponse.Error("0A000", "Try SELECT 42").Build());
    Send(session.Ready());
}

void Send(Message reply) => stream.Write(reply.GetBytes());

Message? Receive()
{
    while (true)
    {
        if (parser.TryParse(buffer.AsSpan(0, pending), out var message, out int used))
        {
            pending -= used;
            buffer.AsSpan(used, pending).CopyTo(buffer);
            return message;
        }
        if (pending == buffer.Length) throw new InvalidDataException("Frame too large");
        int read = stream.Read(buffer.AsSpan(pending));
        if (read == 0) return null;
        pending += read;
    }
}
```

Run `dotnet run`. Leave this terminal open when it prints
`Listening on 127.0.0.1:55432`.

## Connecting with psql

In a second terminal, start a clean session. The options skip local startup
scripts and request a direct, unencrypted connection for this exercise.

```sh
psql -X "host=127.0.0.1 port=55432 user=demo dbname=answer sslmode=disable gssencmode=disable"
```

Enter `SELECT 42;` exactly as shown. Answer compares the text literally.

```text
 n
----
 42
(1 row)
```

Try `SELECT 7;` and then `SELECT 42;` again. The first command fails, but
the second still works. Enter `\q` to close the connection. The server
exits too. Restart it after each edit.

## Understanding the conversation

{{sequence:Query RowDescription DataRow CommandComplete ReadyForQuery}}

The heading `n` comes from `RowDescription`. The number comes from `DataRow`.
`CommandComplete` counts the rows. `ReadyForQuery` returns control to the
client, even after the unsupported query.

Answer handles one command at a time, caps incoming frames at 64 KiB and
closes on unexpected message kinds. Keep this file for the next chapters.

Next, [see what happens before the first query](tutorials.md).

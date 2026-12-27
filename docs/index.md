# Discover Pgnoli

What happens when you type `SELECT 42;` in `psql`? The client sends a
question over a socket. It expects a description of the answer, the answer
itself and a signal that it can ask another question.

Pgnoli is a .NET library for reading and writing those PostgreSQL messages.
You decide what the query means. In this guide, **Answer** starts with a
single integer and grows into a small server that can echo a parameter and
return a table from memory.

[Build Answer and connect with psql](quickstart.md)

## What can I build?

* **A query endpoint.** Let a PostgreSQL client read data from your own engine.
  Start with [a table of three answers](results.md).
* **A protocol test double.** Send a predictable sequence of rows or errors to
  exercise a driver. Try [recovering after a failed command](queries.md#error-recovery).
* **A traffic inspector.** Follow the two directions of an exchange and see
  how a column description gives meaning to the following bytes.
  Start with [reading replies](concepts.md#reading-server-replies).

## How Pgnoli works

| When the client… | Pgnoli provides | Your application decides |
| --- | --- | --- |
| Connects | A `Startup` message and a `SessionContext` | Who can connect and which settings to accept |
| Sends SQL | A `Query` with the original text | How to execute it |
| Supplies parameters | A prepared statement and a bound portal | How to interpret each value |
| Requests results | Column descriptions, type handlers and row serializers | Which rows to send and when to finish |

You own the network connection, transport security, authentication and
transaction semantics. You can also use the [message codecs](concepts.md)
on their own, without opening a socket.

## Installation

In an existing .NET project, run `dotnet add package Pgnoli`. The guide uses
a .NET 8 console project with implicit usings and nullable reference types
enabled. If you are building from source, see [Contributing](contributing.md).

## Follow one connection

1. [Start the server](quickstart.md) and ask for 42.
2. [Establish a connection](tutorials.md) and inspect the startup settings.
3. [Process queries](queries.md) and let the client choose the number.
4. [Return results](results.md) with two columns and missing values.
5. [Drive the connection](protocol.md) and let Pgnoli handle synchronization.
6. [Work with data](types.md) and compare text with binary.
7. [Work with the wire](concepts.md) and read the conversation in both directions.

Use the [examples](examples.md) to pick up at a particular step or check
[protocol support](compatibility.md) for a specific package.

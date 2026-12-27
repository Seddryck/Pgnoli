# Build a PostgreSQL-compatible server in .NET

Pgnoli turns PostgreSQL v3 frames into .NET messages and serializes responses.
Your application accepts connections, authenticates users, runs commands and
keeps track of the session. It can handle a fixed set of commands or route
requests to an existing query engine.

**[Return 42 from your first query](quickstart.md)** in a console application
with no database. Inspect the wire bytes and see when the client can send
another request.

## Follow a session

1. [Recognize frame boundaries](concepts.md) when socket reads split or combine requests.
2. [Accept a connection](tutorials.md#startup-and-authentication) and report session settings.
3. [Serve a simple query](tutorials.md#simple-query) and recover from an error.
4. [Bind parameters](tutorials.md#parameterized-query) and request a binary result.
5. [Return several rows](tutorials.md#returning-result-sets), including NULL and empty values.

## Look up an implementation detail

| I need to… | Start here |
| --- | --- |
| Identify a tag or inspect a frame | [Message reference](messages.md) |
| Choose an OID, CLR type or field format | [Type system](types.md) |
| Find a class or method signature | [Public .NET API](reference.md) |
| Check a package's supported operations | [Compatibility and limitations](compatibility.md) |
| Add a private message or handler | [Extension examples](extensions.md) |
| Upgrade an existing server | [Protocol design and migration](design.md) |

[Source and contribution guide](https://github.com/Seddryck/Pgnoli/blob/main/CONTRIBUTING.md)

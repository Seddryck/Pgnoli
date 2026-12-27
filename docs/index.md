# Build a PostgreSQL-compatible server in .NET

Pgnoli turns PostgreSQL v3 frames into .NET messages and serializes responses.
Your application accepts connections, authenticates users, runs commands and
keeps track of the session. It can handle a fixed set of commands or route
requests to an existing query engine.

Read the [design and migration guide](design.md) before upgrading an existing server.

# Pgnoli

[Developer guide](https://seddryck.github.io/Pgnoli/) · [NuGet](https://www.nuget.org/packages/Pgnoli/) · [CI](https://github.com/Seddryck/Pgnoli/actions/workflows/ci.yml) · [Coverage](https://codecov.io/gh/Seddryck/Pgnoli)

Build a PostgreSQL-compatible server in .NET. Pgnoli parses frontend frames and
encodes backend responses for protocol v3. Your application owns transport,
authentication, session state and query execution. You choose the query language.

## Quickstart

```sh
dotnet add package Pgnoli
```

For asynchronous reads and batched writes over .NET pipes, install
[`Pgnoli.Server`](docs/design.md#asynchronous-message-streaming). It includes
the core package as a dependency.

[Run a local server and connect with psql](https://seddryck.github.io/Pgnoli/quickstart.html).
Start with `SELECT 42;`, then [bind a parameter](https://seddryck.github.io/Pgnoli/queries.html)
and [return a table from memory](https://seddryck.github.io/Pgnoli/results.html).

## About

Check [package targets and tests](https://seddryck.github.io/Pgnoli/frameworks-matrix.html)
and [protocol coverage](https://seddryck.github.io/Pgnoli/messages-matrix.html)
before choosing a release. See [message ownership and migration](docs/design.md)
when upgrading. To build from source, follow [CONTRIBUTING.md](CONTRIBUTING.md).

[Apache 2.0](https://github.com/Seddryck/Pgnoli/blob/main/LICENSE)

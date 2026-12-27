# Pgnoli

[Developer guide](https://seddryck.github.io/Pgnoli/) · [NuGet](https://www.nuget.org/packages/Pgnoli/) · [CI](https://github.com/Seddryck/Pgnoli/actions/workflows/ci.yml) · [Coverage](https://codecov.io/gh/Seddryck/Pgnoli)

Build a PostgreSQL-compatible server in .NET. Pgnoli parses frontend frames and
encodes backend responses for protocol v3. Your application owns transport,
authentication, session state and query execution. You choose the query language.

## Quickstart

```sh
dotnet add package Pgnoli
```

[Return 42 from a complete request](https://seddryck.github.io/Pgnoli/quickstart.html).
The [consumer test](Pgnoli.ConsumerTests/QuickstartTest.cs) runs the example
without a socket or database. Continue with [wire framing](https://seddryck.github.io/Pgnoli/concepts.html)
and the [session tutorials](https://seddryck.github.io/Pgnoli/tutorials.html).

## About

Check [package targets and tests](https://seddryck.github.io/Pgnoli/frameworks-matrix.html)
and [protocol coverage](https://seddryck.github.io/Pgnoli/messages-matrix.html)
before choosing a release. See [message ownership and migration](docs/design.md)
when upgrading. To build from source, follow [CONTRIBUTING.md](CONTRIBUTING.md).

[Apache 2.0](https://github.com/Seddryck/Pgnoli/blob/main/LICENSE)

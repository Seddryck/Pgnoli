# Contributing to Pgnoli

To try a new idea in your own application, start with a
[custom type or message](extensions.md). To change what every Pgnoli
application can read or write, work in the library.

## Design principles

A message knows its payload. The serializer owns framing. A type handler
works on a single field. For example, changing how 42 becomes four bytes
belongs in a handler. Changing how a missing field is marked belongs in the
row serializer. Read [Protocol design](design.md) before changing either
contract.

## Extending the library

* For a message, add the payload and public construction API in
  `Pgnoli/Messages`. Check dispatch in the appropriate direction, including
  any startup or authentication discriminator.
* For a type, register the OID and supported formats in `Pgnoli/Types`.
  Test the field on its own, then use it in a row with a NULL neighbour.

## Testing

Use the .NET 11 SDK and an installed target runtime. Start with one fixture.
For example, to check the session used by Answer, run the following command
from the repository root.

```sh
dotnet test Pgnoli.ConsumerTests -f net8.0 --filter FullyQualifiedName~SessionTest
```

Put independently specified wire bytes in `Pgnoli.Testing`. Exercise the
public API in `Pgnoli.ConsumerTests`. The guide programs are also compiled
against a packed library by `build/check_examples.py`.

## Building and releasing

Run `dotnet tool restore` and `python build/site_build.py --guide-only --serve`
to preview the guide with the .NET 8 runtime and Python 3.11 or later.
Open [the local site](http://localhost:8080/Pgnoli/). The full Reference
requires a matching archive, checksum and NuGet package.

See the [contributor instructions](https://github.com/Seddryck/Pgnoli/blob/main/CONTRIBUTING.md)
for build commands, release checks and publishing.

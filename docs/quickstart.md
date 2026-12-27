# Return 42 to a PostgreSQL client

Use Pgnoli when you want a .NET application to speak PostgreSQL wire protocol v3.
This first exchange runs in memory, starting just after login. The host supplies
the request bytes, chooses an answer and writes the response. A live host must
also handle sockets, TLS, authentication and per-connection state.

## Create a console project

Install the .NET 8 SDK for this example. Check the [framework matrix](frameworks-matrix.md)
if you target another runtime. The .NET 11 SDK is needed to build the full
repository, not to consume its .NET 8 assembly.

```sh
dotnet new console -n Answer -f net8.0
cd Answer
dotnet add package Pgnoli --version {{version}}
```

Use `dotnet add package Pgnoli` without the version to select the latest stable package.
In a PR preview, install the matching CI package from a local NuGet source.

## Replace Program.cs

The first byte is `Q`. The next four bytes give the length. The remaining bytes
spell `SELECT 42` followed by a zero byte. The host recognizes exactly that command.
A simple query returns text fields. A live transport would write each byte array
in order instead of printing its hex representation.

{{sample:imports first-response}}

## Run and inspect the response

Run `dotnet run`. Expect these five lines.

```text
SELECT 42 (15 bytes)
RowDescription 540000001A00016E00000000000000000000170004000000000000
DataRow 440000000C0001000000023432
CommandComplete 430000000D53454C454354203100
ReadyForQuery 5A0000000549
```

The schema describes one `int4` column called `n`. Find `34 32` at the end of
the row. Those are the UTF-8 bytes for 42. The command tag says one row was
returned. The final `49` is `I` (idle), so the client can send another request.

See <xref:Pgnoli.Messages.Frontend.FrontendParser>,
<xref:Pgnoli.Messages.Message> and the [public API](reference.md).
Continue with [framing and partial reads](concepts.md).

Check [int4 support](types-matrix.md#oid-23) and the [Query entry](messages-matrix.md#frontend-query).

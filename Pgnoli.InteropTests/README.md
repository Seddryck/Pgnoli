# Real-client interoperability

The tests open connections to an ephemeral IPv4 loopback port.
The server uses the public Pgnoli parser and serializers. It accepts only the
fixture commands and needs no PostgreSQL installation or database credentials.
The 30-second limit covers startup, client execution and shutdown.

The Npgsql job also runs `CopyTests.Npgsql` on .NET 10 with test-only Apache.Arrow
23.0.0. It exports UTF-8 CSV in one frame and one-byte chunks, then three Arrow
IPC batches in one frame, 64 KiB chunks and 97-byte chunks. Each successful
export is followed by SELECT 42. A final scenario checks that a server error
after the Arrow end marker reaches the raw reader.

The same job runs `ImportTests.Npgsql` over one connection. It uploads CSV
with a multiline field, a 40,000-character field, direct Arrow IPC and the
same IPC bytes in 97-byte writes. It then cancels partial Arrow and CSV
uploads and completes another CSV upload on that connection.

Run `dotnet test Pgnoli.InteropTests --filter FullyQualifiedName~LibpqTls`
with Python and Psycopg 3.3 linked to libpq 18. Use
`--filter FullyQualifiedName~LibpqVersions` in the same environment for
explicit min/max bounds, downgrade, strict rejection, cancellation over a
second connection with a 3.2 key and a successful query. Keep these tests
separate from the pinned Psycopg 3.2.10 fixture. TLS tests use a temporary
certificate for SSLRequest and direct TLS.

The `CancellationTests.Npgsql` scenario waits for a streaming producer to
block, calls `NpgsqlCommand.Cancel()` and checks SQLSTATE 57014 before
reusing the same connection for SELECT 42.

## Scenario matrix

| Scenario | Npgsql 10.0.3 | psql 17.6 | pgJDBC 42.7.8 | Psycopg 3.2.10 |
| --- | --- | --- | --- | --- |
| Startup, server version, readiness, repeated requests and Terminate | Yes | Yes | Yes | Yes |
| Simple Query | Unsupported by this driver API | Yes | Yes | Yes |
| Parameterized Parse, Bind and Execute | Yes | `\bind` | Prepared twice | Yes |
| Text rows, Unicode, NULL, empty string and exact decimals | Yes | Yes | Yes | Yes |
| Binary results | All columns | Unsupported by psql | Integer and decimal on reuse | All columns |
| Three extended queries per Sync, middle error and connection reuse | NpgsqlBatch | — | — | Pipeline mode |
| Empty result | Extended | Simple | Simple | Simple |
| BEGIN, COMMIT, BEGIN, ROLLBACK and ready states | Yes | Yes | Yes | Yes |
| ERROR 22012, Sync, ready and successful SELECT 42 | Yes | Yes | Yes | Yes |
| Division by zero in a transaction, then SELECT rejected with 25P02 | Extended | Simple | Simple | Extended then simple |
| End failed transaction and retry SELECT successfully | ROLLBACK | ROLLBACK | ROLLBACK | COMMIT returns ROLLBACK |

After an error inside a transaction, Sync restores extended query processing
while ReadyForQuery still reports a failed transaction (`E`). The next query
fails until the client ends the transaction. An error outside a transaction
leaves the connection idle (`I`).

The pipeline tests send three groups on one connection. NpgsqlBatch sends
one Sync per batch with its default error barriers disabled. A standalone
retry sends the third Sync. Psycopg calls `pipeline.sync()` after the
successful group and the failing group. Leaving the pipeline sends the
third Sync for the retry. Both traces show the third Execute of the failed
group reaching the server without reaching the execution handler. The
first result survives, the error is 22012 and the retry returns 43.

Npgsql disables catalog loading and requests unknown result types for its text
read. pgJDBC uses `extendedForPrepared` and assumes the fixture server version
at startup to avoid session setup SQL. Its first prepared execution learns
the column types. The second keeps the label in text. psql uses verbose
errors and a distinct NULL marker. Psycopg uses autocommit and explicit
transaction commands. Missing tools or wrong versions fail the selected test.

## Run one client

Use the .NET 11 SDK and .NET 10 runtime from the repository root. This project
is outside the solution so the existing suites need no external clients.
Only install the tools for the selected test.

| Client | Prerequisite | Command |
| --- | --- | --- |
| Npgsql | Restored by NuGet | `dotnet test Pgnoli.InteropTests --filter Name=Npgsql` |
| psql | Put psql 17.6 on PATH | `dotnet test Pgnoli.InteropTests --filter Name=Psql` |
| pgJDBC | JDK 17+ on PATH and `PGJDBC_JAR` set to the absolute path of [postgresql-42.7.8.jar](https://repo.maven.apache.org/maven2/org/postgresql/postgresql/42.7.8/postgresql-42.7.8.jar) | `dotnet test Pgnoli.InteropTests --filter Name=PgJdbc` |
| Psycopg | In a Python 3.12 or 3.13 environment run `python -m pip install "psycopg[binary]==3.2.10"` | `dotnet test Pgnoli.InteropTests --filter Name=Psycopg` |

Append `--logger "console;verbosity=detailed"` to see versions and the message
sequence. Lines starting with `>` come from the client and `<` from the server.
The trace includes SQL, result formats in column order and ready states.
CI retains each trace in the corresponding `interop-<client>` TRX artifact.

To add a scenario, pass a session responder and client delegate to
`LoopbackServer.RunAsync`. The transport owns the listener, incremental parsing
(up to 64 KiB per incoming frame), cancellation and termination. The responder
owns the per-connection state. The sample queries are deterministic fixtures
and implement no general SQL evaluation.

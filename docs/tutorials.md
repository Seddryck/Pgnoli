# Serve a session in memory

Start with the [console project](quickstart.md). Replace Program.cs with the
first block, then append each block in order. Run `dotnet run` after each
step. The client generates complete frames. `Receive` decodes exactly one.
`Send` collects the bytes you would write to the socket. Each printed line
includes both directions. Use the [receive loop](concepts.md) on a real connection.

## Startup and authentication

An optional [SSL request](messages-matrix.md#frontend-sslrequest) comes first.
The host writes the single byte `S` and negotiates TLS before reading Startup,
or `N` to decline when policy permits. Neither answer is a tagged frame.
The host enforces transport policy and verifies credentials. This trusted
in-memory exchange skips challenges. Checking a username alone cannot authenticate
a network client. [Authentication messages](authentication-matrix.md) carry the
exchange. Send Ok only after accepting the peer. Send a fatal ErrorResponse and
disconnect on failure. Report the negotiated parameters before signaling idle.

{{sample:imports session-imports startup}}

Expect `Startup Ok ParameterStatus ReadyForQuery`. Keep the same parser and output
list for the following commands. Each ReadyForQuery here carries idle status.

## Simple query

Route the recognized SQL to a constant. Send a schema, then one row per result
and one completion tag. An unsupported request gets an error and returns to idle.

{{sample:simple}}

Expect `Query RowDescription DataRow CommandComplete ReadyForQuery` followed by
`Query ErrorResponse ReadyForQuery`. The next request succeeds on the same connection.
For an empty SQL string, send [EmptyQueryResponse](messages-matrix.md#backend-emptyqueryresponse)
and ReadyForQuery. A SELECT that returns zero rows still has a schema and a completion tag.

## Parameterized query

Keep the prepared SQL and its OIDs under the statement name. Bind associates
a portal with that statement, its parameter values and requested output formats.
In a real session, key both collections by their names and release them at Close
or the appropriate session or transaction boundary. This example keeps just one
of each in local variables.

Format count zero means text, one means a shared format, otherwise supply one
per value. A parameter length of -1 is SQL NULL. The host converts text 42 to
[int4](types-matrix.md#oid-23) and requests binary output. Describe targets
the portal here. Describing a prepared statement would also require
[ParameterDescription](messages-matrix.md#backend-parameterdescription).
For a command with no result columns, send [NoData](messages-matrix.md#backend-nodata)
in place of RowDescription. Only a statement description includes parameter OIDs.

This Execute requests all rows. When a positive row limit leaves rows pending,
send [PortalSuspended](messages-matrix.md#backend-portalsuspended) and keep the
portal position for the next Execute. Send CommandComplete when execution
finishes. A [Flush](messages-matrix.md#frontend-flush) asks the host to deliver
buffered output immediately. It has no response of its own and leaves the
extended cycle open until Sync.

{{sample:extended}}

Expect `Parse ParseComplete Bind BindComplete Describe RowDescription Execute DataRow CommandComplete Sync ReadyForQuery`.
An extended-query error changes the control flow. Return ErrorResponse, discard
messages through Sync and then send ReadyForQuery reflecting the transaction
state. The sample throws on inputs outside its fixed script. See the
[Bind upgrade checklist](design.md#upgrading-parameterized-bind-exchanges).

## Returning result sets

The last simple query returns three rows. Keep the same field order and reuse
one serializer for the batch. The last two labels distinguish NULL from a
present string of zero bytes.

{{sample:result-set}}

Expect `Query RowDescription DataRow DataRow DataRow CommandComplete ReadyForQuery`.
The values are (42, answer), (43, NULL) and (44, empty string). The tag is
`SELECT 3`. See [serializer reuse](design.md#reusing-a-row-serializer).

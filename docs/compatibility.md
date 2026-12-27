# Read the compatibility report

Each matrix names the NuGet version and links to the source commit that
produced it. In a pull request or local preview the inputs can come from an
unreleased CI build. Compare the version with your project's package before
adopting an example.

| Matrix | What to check |
| --- | --- |
| [Protocol messages](messages-matrix.md) | Direction, tag or startup discriminator, parser dispatch, serialization and wire evidence |
| [PostgreSQL types](types-matrix.md) | OID, CLR default, supported reads and writes by format, and value restrictions |
| [Authentication](authentication-matrix.md) | Challenge, response and success messages available for the host's login policy |
| [.NET compatibility](frameworks-matrix.md) | Package targets, actual runtime major and results of both test suites |

## Status legend

**Public** means a consuming application can use the operation.
**Internal** means Pgnoli dispatches the message in its internal backend parser.
**Unregistered** means the general parser does not dispatch that variant.
A public writer can still exist. **Yes** and **No** identify registered operations.
A listed limitation narrows the domain of values you can safely exchange.

A **wire fixture** tests example bytes and checks the expected dispatch or
rejection. A **round trip** exercises one value in both directions. **Rejected**
confirms the format selection throws. **Missing** or **Unknown** indicates
absent evidence. **Passed** means every test in that suite passed. **Incomplete**
covers partial or skipped execution. **Failed** indicates at least one failure.
A package target can run on a newer runtime through roll-forward.

## Check these boundaries before deploying

* [SSL negotiation](messages.md#frontend-sslrequest) and authentication require
  host policy. Do not send an unsupported challenge. Check each R subtype
  separately and distinguish it from [the client's reply](messages.md#frontend-password).
* The internal backend parser dispatches authentication subtypes 0, 3 and 5
  and [ParameterDescription](messages.md#backend-parameterdescription).
  A statement Describe reports parameter OIDs before RowDescription or
  [NoData](messages.md#backend-nodata). A portal Describe skips the OIDs.
* [Flush](messages.md#frontend-flush) and [PortalSuspended](messages.md#backend-portalsuspended)
  leave the extended cycle open. Keep the portal position in the host.
* Check consumers of interval columns when upgrading. A wire schema selects
  `PgInterval` and preserves calendar months. An explicit `TimeSpan` conversion
  throws for nonzero months in either format. Review [type selection](types.md)
  and recreate serializers when [field formats or settings change](design.md#reusing-a-row-serializer).
* Coordinate both peers for the [Bind layout change](design.md#upgrading-parameterized-bind-exchanges).
  Review [snapshot migration](design.md#snapshot-semantics) before reusing input buffers.

An absent row gives no assurance of support. Check the installed version and
the [public API](reference.md) before depending on an open feature request.

# Metrics and tracing

Both packages use the **Pgnoli** meter and activity source. The core library
can run alone. On .NET 6 it references System.Diagnostics.DiagnosticSource
for the active session counter. Other targets use the runtime APIs.

## Collect in the host

Register listeners before accepting connections. For example, an application
using OpenTelemetry hosting, the Prometheus exporter and the OTLP exporter
can register the following providers. The host supplies the exporter packages,
scrape endpoint and collector settings.

```csharp
services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics
        .AddMeter("Pgnoli")
        .AddPrometheusExporter())
    .WithTracing(tracing => tracing
        .AddSource("Pgnoli", "MyHost")
        .AddOtlpExporter());
```

To measure connection lifetime, replace the [manual loop](design.md#asynchronous-message-streaming)
with the following call. The helper owns and disposes the dispatcher. The host
still completes the pipes. A manual loop retains codec, dispatch, read, flush
and result telemetry but owns connection lifetime measurement itself.

```csharp
var reader = new FrontendMessageReader(connection.Input);
var writer = new BackendMessageWriter(connection.Output);
var dispatcher = new MessageDispatcher(writer, authentication: login, simple: queries, extended: portals);
await PgConnection.RunAsync(reader, dispatcher, token);
```

See the [in-process example](https://github.com/Seddryck/Pgnoli/blob/main/Pgnoli.ConsumerTests/TelemetryConsumerTest.cs)
for collection with just MeterListener and ActivityListener.

## Measurement boundaries

Wire sizes include the optional tag and four length bytes. A direction of
`received` means a successful first decode in either parser or a direct message
read. Incomplete TryParse attempts, cached reads and GetBytes snapshot copies
contribute nothing. Parsing the same input again as a new message is a new decode.
`encoded` means a fresh frame, including a builder or explicit Serialize call.
`sent` means BackendMessageWriter successfully flushed the batch to its pipe.
The peer may still disconnect before reading it.

| Instrument | Kind and unit | When it changes |
| --- | --- | --- |
| `pgnoli.messages.received` | Counter, messages | Once per decoded frame |
| `pgnoli.bytes.received` | Counter, bytes | Consumed prefix only |
| `pgnoli.messages.sent` | Counter, messages | Flushed frame count by kind |
| `pgnoli.bytes.sent` | Counter, bytes | Flushed wire bytes by kind |
| `pgnoli.message.size` | Histogram, bytes | One sample per encoded or received frame |
| `pgnoli.serialization.duration` | Histogram, seconds | Successful frame construction including payload encoding |
| `pgnoli.deserialization.duration` | Histogram, seconds | Successful frame validation and payload decoding, excluding parser dispatch and input snapshots |
| `pgnoli.protocol.errors` | Counter, errors | One per rejected parse, truncated pipe frame, failed codec operation or state machine error response |
| `pgnoli.rows.sent` | Counter, rows | Flushed DataRow frames |
| `pgnoli.copy.bytes` | Counter, bytes | CopyData payload on receive or successful flush, excluding five header bytes |
| `pgnoli.sessions.active` | UpDownCounter, sessions | +1 on RunAsync entry and −1 on exit, including EOF, cancellation and faults |
| `pgnoli.connection.duration` | Histogram, seconds | RunAsync lifetime including authentication and idle reads |

Filter by `direction` and `message.kind`. Built-in kinds use their type names.
External types share `other`. Errors use `stage` with parse, decode, encode,
truncated or protocol. A cancelled operation or transport exception marks the
corresponding span. Failed flushes discard pending measurements even when some
bytes may have reached the peer. Close the connection without replaying the batch.

COPY bytes are a subset of wire bytes. Both parsers count the payload of each
decoded CopyData frame. The writer counts backend CopyData payloads after a
successful flush. Reading a frame in smaller pieces or splitting one write
across several frames leaves the total unchanged. CopyDone, CopyFail and
private messages do not contribute. COPY row counts are separate from DataRow
frames and do not increment `pgnoli.rows.sent`.

PgConnection.RunAsync supports [imports](design.md#streaming-copy-from-stdin)
and [exports](design.md#chunked-copy-to-stdout) inside dispatch. Pass the same
reader's ReadAsync to CopyInStream.Import. Return CopyOutStream.Export for
downloads. Each adapter runs in one `pgnoli.copy.in` or `pgnoli.copy.out`
span under dispatch. A failed transfer marks that span as an error without
recording the client's failure reason. Only the parameterless QueryResult.CopyIn()
and QueryResult.CopyOut() handoffs require a manual loop.

## Follow an exchange

A typical trace for a simple query looks like this.

```text
pgnoli.connection
  pgnoli.read
  pgnoli.startup
    pgnoli.receive
    pgnoli.authenticate
    pgnoli.flush
  pgnoli.read
  pgnoli.query
    pgnoli.receive
    pgnoli.dispatch
      host.execute
      pgnoli.response
        pgnoli.result
    pgnoli.flush
```

Inside a handler, call `using var execution = source.StartActivity("host.execute");`
on a host-owned `ActivitySource("MyHost")` around query execution.
Each challenge reply has a `pgnoli.authentication` span. Extended requests
have one `pgnoli.extended` span per dispatch. Inspect the receive phase, action
and recovering flag for ignored requests. After an extended error, the Sync
that resumes processing appears as `pgnoli.recovery`.

PgResponseWriter records one result span per open result with the number
of rows written in that result or portal segment. These rows can still be
buffered. Use the sent counter to track successful flushes. Traces exclude
query text, bound values, credentials, connection identifiers, raw bytes,
row contents and exception messages. Apply the same rules in host spans.
Listener exceptions are isolated from protocol operations. A failing
listener can lose observations.

## Measure synchronous codec overhead

Run the explicit benchmark on one installed target. This PowerShell example
disables tiered compilation for the test process to reduce warm-up variation.

```powershell
$env:DOTNET_TieredCompilation = '0'
dotnet test Pgnoli.ConsumerTests -c Release -f net10.0 --filter FullyQualifiedName=Pgnoli.ConsumerTests.TelemetryConsumerTest.MeasureCodecOverhead --logger "console;verbosity=detailed"
```

Example .NET 10 Release run on Windows. Rates are medians of five warmed runs.
The enabled column uses no-op callbacks for every metric. Both runs exclude
network I/O, activity sampling and export.

| Operation | Off, operations/s | On, operations/s | Off, bytes/op | On, bytes/op |
| --- | ---: | ---: | ---: | ---: |
| Encode SELECT 1 | 25,813,113 | 5,572,956 | 320 | 320 |
| Retry a partial query and decode two segments | 7,585,930 | 3,848,478 | 176 | 176 |
| Encode 1,000 binary integer rows | 8,051 | 3,992 | 520,000 | 520,006 |

These figures depend on hardware, runtime and listeners. Each row batch is
one operation. GC.GetAllocatedBytesForCurrentThread includes transient
allocations and excludes work on other threads. An await can resume on a
different thread, so subtracting these counters across asynchronous operations
does not measure connection allocations.

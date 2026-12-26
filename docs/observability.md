# Observability

CloudShell treats observability as a set of related but separate resource
signals. Logs, resource activity, traces, metrics, monitoring, usage, and
health have different ownership and query shapes. They should not be collapsed
into one generic text-log model.

## Signal Types

| Signal | Owner | Purpose |
| --- | --- | --- |
| Logs | Provider or runtime integration | Source-addressed operational streams such as process output, container logs, provider logs, or file-backed logs. |
| Resource events | Control Plane / Resource Manager | Actor-attributed platform activity such as actions, lifecycle milestones, deployment updates, and provider procedure milestones. |
| Traces | Application/runtime telemetry ingestion | Correlated spans used for request and workflow investigation. |
| Telemetry metrics | Application/runtime telemetry ingestion | Time-series application or runtime measurements retained for telemetry views. |
| Resource monitoring | Provider/resource manager integration | Current provider-observed resource metrics such as CPU, memory, network, process, and runtime materialization state. |
| Usage | Control Plane persisted samples | Historical provider-observed usage values selected for reporting and trend analysis. |
| Health and liveness | Resource declarations plus Control Plane evaluation | Probe declarations and observed results used for resource status, liveness, and recovery decisions. |

Application/runtime telemetry belongs under Telemetry. Provider-observed
resource monitoring belongs under Management > Monitoring. Platform activity
belongs under Activity. This taxonomy keeps user-facing views aligned with
ownership boundaries.

The operations workspace and resource monitoring views load their initial
snapshot during server rendering, then start periodic refreshes after the first
interactive render. Provider UI extensions should follow the same lifecycle so
slow runtime queries cannot keep a static page response waiting on recurring
refresh work. Disposing the interactive component stops its polling.

## Logs

The Logs workspace renders its loading surface before discovering sources.
Source-discovery failures stay within the explorer with a Retry action instead
of interrupting the shell. Refreshing the Sources inventory does not start a log
stream. Its scrolling source table is keyboard-focusable with a visible focus ring.
The inventory wraps long source names and distinguishes the selected row from hover.
On narrow screens selecting a log entry replaces the scrolling list with
its details. Close or Escape returns focus to the row. Wide layouts keep
the stream and details side by side. With Wrap off, multiline entries show
their first line. Select the entry for the original message or enable Wrap
to read it in the stream.

Search and severity narrow the loaded log window, including newly streamed
or older entries as they arrive. Search covers the full message, source,
category, event ID, exception summary, trace and span IDs, and structured field
names and values. Opening an entry reveals the first match in the message.
These controls combine with the trace and Structured only filters. Changing
the requested source, resource or trace resets the local filters.

Logs are discovered through source metadata and read by source ID. A log source
can come from:

- a resource `ResourceLogSource` declaration
- an `ILogSourceContributor`
- an `ILogProvider` that contributes provider-owned or runtime-discovered
  sources

The Control Plane merges source declarations and contributed sources through
the log-source catalog. Consumers use `ILogManager`; providers implement
`ILogProvider` and materialize `ILogSourceSession` values for bounded history
reads, live streams, or both. A single-source consumer opens a session with one
source ID; there is no separate source-read API.

When a provider supplies readable default container logs for individual producers
on the same resource, those sources replace an unbound provider-default process
console in the catalog. Each replica keeps its source ID, format and capabilities.
A separately bound process console remains available. This lets All logs and
the dashboard open the same sources without requesting a nonexistent reader.

Consumers that need a common view over several sources open an `ILogSession`
through `ILogManager.OpenLogSessionAsync(...)`. The session is an
operation-scoped fan-in boundary owned by the Control Plane: it opens the
selected provider sessions once, merges bounded reads chronologically, fans in
live-capable sources through one bounded stream, and disposes every underlying
reader when the consumer disconnects. `LogSessionEntry` preserves the stable
`SourceId` beside each `LogEntry`; consumers must not infer source identity from
the display-oriented `LogEntry.Source` value.

Sessions are the public integration model for combined logs. Providers still
implement one source at a time and may share physical readers behind their
`ILogSourceSession` implementations. Extensions, remote clients, CLIs, and the
CloudShell UI consume the same `ILogSession` contract instead of creating
parallel provider subscriptions themselves.

The log manager does not collect, record, persist, rotate, or retain provider
logs. Those responsibilities remain with the source owner or its backing log
system. A source session may read buffered process output, page and tail a
file, follow a container runtime, or delegate query and streaming to an
external system such as Loki. This keeps the Control Plane on the authorization,
catalog, and operation-scoped coordination path rather than making it a log
data plane. Providers may share readers or move fan-in into their backing
system without changing the consumer contract.

`LogSourceCapabilities` describe what a source supports; they do not prescribe
how it is implemented. New source kinds and capabilities should extend source
metadata and provider sessions instead of adding provider-specific methods to
`ILogManager`. Query pushdown, reconnect cursors, and partial-source diagnostics
remain compatible future additions to the session model.

`ResourceLogSource` is resource-model discovery metadata. `LogSource` is the
Control Plane projection used for listing, authorization, reading, streaming,
parsing, and rendering.

Current Control Plane routes:

```text
GET /api/control-plane/v1/log-sources
GET /api/control-plane/v1/log-sources/{logSourceId}
GET /api/control-plane/v1/log-sessions/entries?sourceId={logSourceId}
GET /api/control-plane/v1/log-sessions/stream?sourceId={logSourceId}
```

Source-addressed reads are bounded snapshots. Streaming is available only when
the source advertises streaming capability. The session routes accept repeated
`sourceId` query parameters and return source-addressed entry envelopes. The
stream route uses NDJSON and remains open while any selected live-capable
source is producing entries. Non-streaming sources participate in the initial
history window but do not prevent the other selected sources from streaming.
Providers must not advertise `Stream` for an implementation that only replays
the current snapshot and completes. Polling a provider-owned bounded process
buffer is a valid live-follow implementation; it remains a provider concern and
must honor cancellation promptly.

### Log session authorization

The Control Plane verifies log permission and readability of every selected
source when a session opens. With the built-in claims service, changes to
the combined [destination role mappings](authentication-and-authorization.md#destination-role-changes)
for the caller end that session. Changes for unrelated roles and reordering
the same grants have no effect. Any addition or removal in the caller's sets
ends the whole selection, even if another claim still allows a source.

An idle stream receives cancellation at the provider. Providers must honor
the supplied token. The HTTP stream ends without an extra record. Clients
must open a new stream to resume after access returns. A closed in-process
session rejects further snapshot reads. Entries already sent can remain in
client buffers. Custom authorization services own their own change signals.

### Built-in file sources

The built-in `FileLogProvider` opens explicitly declared UTF-8 files through
the same source-session contract. It reads a bounded byte window from the end
of the file, returns only complete lines, follows appended lines, and resets its
cursor when the file is truncated or replaced. Plain-text and JSON console
formats use the common `LogEntryParser`; the process writing the file remains
responsible for recording, flushing, rotation, and retention.

File access is disabled until the Control Plane deployment configures one or
more absolute allowed roots. A declared file must remain inside one of those
roots, and the provider rejects symbolic-link or reparse-point traversal below
the root. The path is revalidated for every read and follow poll.

```json
{
  "CloudShell": {
    "Logs": {
      "Files": {
        "AllowedRoots": ["/srv/cloudshell-apps/logs"],
        "PollInterval": "00:00:00.250",
        "MaxSnapshotBytes": 1048576,
        "MaxLineLength": 65536
      }
    }
  }
}
```

Programmatic resource declarations add a source without changing the manager
or UI API:

```csharp
resources
    .AddDotnetProject("api", projectPath)
    .WithFileLogSource(
        "application-file",
        "Application file",
        "/srv/cloudshell-apps/logs/api/application.log",
        ResourceLogSourceDefinitionValues.JsonConsole);
```

`WithFileLogSource` declares `File` storage plus `Read` and `Stream`
capabilities, and JSON console sources also advertise structured fields. The
provider will not open relative paths or paths outside host
policy. File patterns, rolling-file history across archived files, non-UTF-8
encodings, reconnect cursors, and shared physical tail readers remain separate
provider increments.

## Resource Events And Activity

Resource events are platform-owned activity records. They are not provider log
lines. They record facts such as requested actions, lifecycle milestones,
deployment updates, recovery decisions, and provider procedure milestones.

Consumers use `IResourceEventManager`; Control Plane services append through
the resource event store/sink. Resource Manager presents this stream as
Activity.

Current Control Plane route:

```text
GET /api/control-plane/v1/resource-events
```

The route supports filters for resource id, event type, triggering actor,
trace id, span id, time range, and maximum record count.

Activity requests up to 100 events. Above eight events it offers local search,
severity filtering and pages of eight. Search covers the full message, event
type and display name, actor, trace ID and span ID. Group counts reflect all
local matches across pages. Clearing search and severity leaves the Control
Plane query intact. Open **Full message** to read a long event.

## Traces And Telemetry Metrics

Metrics renders its loading indicator before querying resource inventory or
metric providers. Query failures stay within the panel with a safe message and
Retry action. Refresh failures retain the previous metrics and monitoring
snapshot with an explicit stale-results warning; changing source clears the old
results. Switching source or scope cancels inventory, metric and monitoring
reads and starts the next query immediately. Polls skip a pending read for the
same selection. Late responses from providers that ignore cancellation cannot
replace the current results or clear the current refresh indicator.
Metric charts flow vertically within the standard bounded panel width. The stream
keeps the available workspace width and has a keyboard-focusable scrolling table.
Summary values use the shared cards and metric icons. Switching between Graphs
and Stream preserves the resource and scope within the current workspace.
Line charts show the newest point, minimum, maximum and point count. Configured
averages and sums appear separately. Count indicators omit the measurement unit.
Stream rows show up to two attributes inline. Larger sets expand on demand.

Traces and telemetry metrics are application/runtime signals retained for
investigation. They are resource-scoped but not embedded in `Resource`.

Consumers use `ITraceManager` and `IMetricManager`. Runtime integrations can
ingest spans and metric points through the Control Plane ingestion routes.
Those ingestion routes are excluded from the public OpenAPI description and
allow anonymous ingestion for local runtime telemetry paths; deployment
configurations must still avoid exposing them as a general public endpoint.

Current Control Plane routes:

```text
GET /api/control-plane/v1/traces
POST /api/control-plane/v1/traces/ingest
GET /api/control-plane/v1/metrics
POST /api/control-plane/v1/metrics/ingest
```

Resource observability metadata can advertise telemetry sources and selectable
scopes such as replicas, workers, partitions, or runtime containers. Views can
use those scopes for trace and metric filtering.

If the selected app has no direct spans or metric points, Recent traces and the
Traces and Metrics explorers query the app's telemetry scope. They include only
readable runtime resources owned by the app whose records carry its scope ID.
The producer IDs stay intact. Explicit scope selections and trace detail queries
keep their original filters. The fallback uses the current inventory, so it
does not recover telemetry from producers that have already disappeared.

When no retained points are available, Metrics can show a current monitoring
snapshot from the resource and its replicas. A populated snapshot replaces the
empty stream message. These live values do not create historical metric points.

The Traces explorer renders a shared loading indicator before its initial query.
A failed refresh retains the last successful spans and selected span, with a local
retry warning that identifies the displayed results as potentially stale. Changing
source, scope or trace clears the snapshot, cancels the previous read and
starts the new query immediately. Traces and Metrics share the same refresh
logic. Late responses cannot change the active view or its loading state.
Recent traces groups up to 200 loaded spans by trace ID and sorts the entire
result before paging through eight traces at a time. Duration bars use the same
scale across pages of matching traces. Search covers operation and service names,
partial trace IDs and exact span IDs in the loaded window. **Errors only** includes
traces with failures anywhere in the loaded spans. Both filters preserve the
full loaded trace's timing, span count and error count. Changing the sort order,
search or error filter returns to the first page. Changing source clears both filters.
Recent trace rows wrap operation names and keep the service preview to two
lines. Narrow lists pair the span count and duration below the operation.
An exact span ID opens that span. Name searches open the earliest matching
operation, falling back to the earliest matching service. Without a span match,
opening a flagged request selects the entry span if it failed. Otherwise,
it selects the earliest visible failure by start time.

Opening a result keeps the current source and telemetry scope, including **All sources**.
In the same explorer, **Back to traces** and browser Back preserve the search,
error filter and sort order. The list returns focus to the opened trace on its
current page when it is still in the loaded results. If it has aged out, the
list keeps the previous page or the last available page. Search text stays in
the component and is not included in copied trace URLs.

The trace summary pairs the entry operation with its selectable full trace ID,
duration, span count and error count. Expand **Services** to inspect the
service breakdown. The legend scrolls independently for large traces.
For registered resources, select a span to open its resource or follow
**Related logs** for the trace and **Related activity** for the trace and
span. If a trace provider returns a span without a matching resource in the
UI inventory, the details omit resource links. The built-in Control Plane
only returns spans whose resource IDs are in the caller's readable inventory.
Trace links from structured logs and activity select the originating span
when its ID is available. Resource log links stay in that resource's Traces
pane. On stacked layouts, **Details** jumps below the waterfall and
**Back to waterfall** returns keyboard focus to the selected span.

For more than eight spans, **Find span** searches operation names, service
names and span IDs in waterfall order. Matches are case-insensitive and can
be partial. Enter and Shift+Enter move forward and backward with wraparound,
as in graph search. The waterfall keeps all rows and timing bars visible in
context. Clearing the finder or typing a term with no matches keeps the last
selection. Opening another trace resets the finder.

The trace waterfall adapts to the width of its panel. Narrow rows display the
operation and service above a full-width timing bar. The service legend, rows
and selected span share a color per service. The legend shows each service's
share of summed span durations, which can include overlapping work. Bar widths
use the elapsed time of the trace, including for sub-millisecond traces.
The explorer keeps the first copy of each span ID per trace. Parent traversal
stops at missing or repeated IDs so partial or cyclic traces remain inspectable.

Registered resources represented in received spans also appear as
trace sources, even without an explicit trace capability declaration. Explicit
resource links can query any visible registered resource; unavailable resources
retain the selection error rather than falling back to another source.

### Telemetry overview layout

The Telemetry overview uses a bounded workspace with navigation and observed
services alongside each other when space permits, stacking on narrow screens.
Logs, traces, metrics, and relationship explorers retain their independent
layouts for data inspection. Shared activity links wrap long service names
without widening their containing panels.

### Service graph loading

Dependencies and Service map share a source selector, refresh controls and inline
summary counts. Trace views show services, connections, received spans and error
spans in the observation window. The error count includes failed root spans
even when they have no request path. Declared dependencies show resource and
dependency totals without the trace window or traffic rates.

Both views load resource inventory and trace spans after their initial render. A refresh publishes both sets together;
a failure retains the previous graph and displays a local Retry action. Concurrent
refresh clicks are ignored, and leaving the view prevents pending responses from
updating it. Declared-dependency empty states direct users to resource dependency
setup rather than requesting trace traffic. On narrow screens the map scrolls
within a keyboard-focusable region so service labels remain readable; request
path cards stack with a vertical connector confined to each row. The Services
list moves below Dependencies when the workspace cannot fit both columns.
Each request path uses its own available width to choose between horizontal
and vertical layouts. Service names and subtitles wrap within the cards.
The workspace
uses the shared panel-content width limit on large screens. Narrow maps stack
linear chains of up to four services vertically. Longer or branching paths retain
the force layout. Rate labels move around cards and other labels. When no clear
position is available, the edge title and Dependencies list retain the rate.
Long graph names preserve the suffix and keep the full name in the accessible label and tooltip.
The shared graph finder searches service names, subtitles and registered resource
IDs. A match highlights direct callers and callees and scopes the ranked paths
and Dependencies list to those connections. The summary and per-service totals
still describe the full graph. Step through matches or clear the search to
restore the full list. Switching tabs and refreshing preserve the current match
while it remains available. Expand a ranked path to read both full names and
its detailed timing and error metrics. Declared-only mode omits trace rankings.

Dependencies shows six paths per page and pages its services independently.
By default the busiest paths come first. Sort by highest p95 latency or most
errors to investigate slow or failing calls. Errors only includes connections
with at least one failed child span. A service's own failed spans do not mark
every connection to it as failed. Sorting and filtering apply before paging.
They leave the map and service totals unchanged. Declared-only mode hides
traffic controls. The map's View connections action clears the errors filter
so all paths for the selected service are available.

On observed paths, **Latest error** opens the most recent failed child span
in the trace waterfall. **Latest call** opens the newest call when it differs.
Links include the trace and span IDs and, for registered targets, the resource
ID. The waterfall retains the surrounding trace. Use the error controls to
step through failures. Refresh keeps your selection while the span is available.
If a linked span is missing, Traces explains why it shows the remaining spans.

### Observed service discovery

The service map includes services observed in trace spans even when they have no
cross-service connection or CloudShell resource registration. A missing parent
span does not imply a missing service or justify inventing a connection. Service
identity uses the reported service name, falling back to resource identity when
unnamed. Parent/child connections compare that resolved identity, and duplicate
span IDs within a trace count only once toward a connection.

The map uses a five-minute observation window and refreshes every five seconds,
with an Auto refresh toggle for inspection. Each edge shows received cross-service
calls per second over that fixed window, with average duration, nearest-rank p95 duration, and observed error percentage
in its details. Tail latency is calculated from received child spans in the
window and is not an unsampled service-wide percentile. Line weight emphasizes busier connections; directional animation
respects reduced-motion preferences. These are observed trace rates, not measured
unsampled request totals. The shell reads at most 1,000 recent spans and displays
a warning when that limit is reached. Sampling, missing parent spans, and the
query cap can omit connections and undercount traffic. Span IDs are deduplicated
within each trace before calculating the window. Failed refreshes retain both
the prior snapshot and its observation timestamp.

Populated checks verified a 90-call connection at 0.3 observed calls/s, pause,
and bounded wide/narrow layouts in both color schemes. Remaining work includes
richer messaging/remote-peer inference, server-side window aggregation beyond
the span cap, and the Control Plane visibility path for traces whose service has
no registered resource: a live ingest check did not return that external service,
even though the map projection preserves it when supplied.

## Monitoring And Usage

Monitoring is provider-observed current resource state. Usage is retained
historical usage data selected from provider observations. See
[Resource Monitoring and Usage](monitoring-and-usage.md) for the canonical
model, persistence boundary, and API routes.

## Health And Liveness

Health and liveness are declared through `health.checks` in
`ResourceDefinition` values. `ResourceHealthCheck` describes the probe type and
source. The Control Plane evaluates probes, stores observations, and derives
resource health/liveness state.

Current Control Plane routes include:

```text
GET /api/control-plane/v1/resource-health
GET /api/control-plane/v1/resources/{resourceId}/health
GET /api/control-plane/v1/resources/{resourceId}/health/snapshots
```

HTTP is the built-in probe source today. Providers can add non-HTTP evaluators
for process, container, runtime, or provider-native signals without making
every health check an HTTP endpoint.

### Health UI

The environment health view lists assessed resources once, ordered with unhealthy
and unknown results before healthy ones. Resource-name search and health-status
filters narrow this list without changing the environment-wide counts. Child
resources remain independently visible so a healthy parent cannot hide a failing
child. Resource links open their detailed health view.

Both environment and resource health views use `ResourceHealthCheckList` from
`CloudShell.Hosting.Components.ResourceManager`. UI extensions can supply declared
`Checks` and observed `Results` to reuse the same presentation without custom
styles. Each check exposes its name, status, and result immediately; a Fluent
accordion reveals probe configuration, resolved endpoint, timing, outcome, and
scope observations. HTTP endpoint, path, and timeout come from the effective
HTTP source and are omitted for provider-native probes. Results match declared
checks by name and probe type when transport serialization changes metadata
object identity. Missing results are shown as **Not checked**, never healthy.
Polling history is available in a separate expandable section. These components
only present manager-owned observations; they do not execute probes themselves.

Resource health loading captures the resource identity for the entire request and
ignores late responses after navigation. Refresh failures keep the last successful
results visible with an out-of-date warning and retry action; provider exception
details are not displayed. Automatic polling begins after interactive rendering
and stops when the view is disposed. The environment health page follows the same
loading and retry pattern, replacing inventory, results, and history together
only after a complete successful load. Polling and manual refresh cannot overlap.

## Permissions

Observability reads are controlled separately from general resource reads.
The grouped permission is `observability.read`, with narrower permissions for
logs, traces, and metrics:

- `observability.logs.read`
- `observability.traces.read`
- `observability.metrics.read`

See [Authentication and authorization](authentication-and-authorization.md)
and [Resource identity and permissions](resource-identity-and-permissions.md).

## Boundaries

- Do not expose secrets in logs, events, traces, metrics, monitoring, usage,
  or health diagnostics.
- Do not treat provider logs as platform activity. Use resource events for
  actor-attributed platform facts.
- Do not embed logs, events, traces, or metric history inside `Resource`.
  Query them through their managers.
- Do not treat provider-observed monitoring as application telemetry. Use
  Monitoring for resource/current provider observations and Telemetry for
  runtime/application investigation.
- Do not require every provider log entry to become structured immediately.
  Source metadata and parser/format metadata can evolve as provider needs are
  proven.

Lifecycle cancellation emits `event.lifecycle.start.cancelled`, `stop.cancelled`, `pause.cancelled`, or `restart.cancelled` under the same `event.lifecycle` prefix. These informational outcomes replace the matching in-progress operation notification using the existing correlation key; they are neither successful completion nor failure. Providers signal cancellation with `OperationCanceledException`. This reports the outcome of a supported cancellation, and does not imply every provider can abort startup.

### Explorer resource selection

The Logs **Sources** tab keeps the source name and action together. Below
66rem of panel width, **Source details** reveals the description, kind, format,
availability and capabilities. The active source remains openable so a user can
return to its stream with the same resource and trace filters. The stream uses
the shell theme for source badges, severity, hover and selection. A source
change hides the previous read until the selected source and merged source
filter match. Structured-only filtering can be cleared even when the new source
has no structured entries.

Select an entry to inspect its message, local timestamp, available metadata
and attributes. The severity uses the same colors as the stream. When a trace
route is available, the trace ID opens its waterfall. Log and span attributes
use the shared responsive definition list and stack labels above values in
narrow panels. Log rows adapt to the list width, including when opening details
or resizing the resource list leaves less room.

The log explorer resource filter includes both a log source owner and its runtime
producer. Selecting a replica therefore includes its console logs even when the
parent application owns the source. Selecting the parent continues to include
its owned replica sources. Resource selectors reflect the current route, including
direct links and browser history navigation.

The trace explorer retains sources discovered from spans while the explorer is
open, even when a selected source or trace returns no spans. Sources are removed
when they leave the current resource inventory; filtering does not erase the
other available source choices.

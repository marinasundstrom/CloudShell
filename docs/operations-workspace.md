# Resource operations workspace

Resources is the CloudShell operations workspace for developers and operators.
It starts with a full-width, compact resource inventory. Selecting a resource
reduces the inventory to a resizable left pane and opens that resource's
customizable dashboard on the right. Dashboard, Logs, Traces, and applicable
standard/provider panes change the adjacent content without removing the list.
Expand returns to the full inventory. All resources selects system scope.
Resource graph in the inventory footer, or Open full graph in the Relationships
widget, opens the interactive graph at `/resources/graph`. On phones the heading
keeps the view switch and refresh action close to the map. The graph fits its
visible canvas on resize until a manual zoom or pan. Find resource searches
visible resources by display name, name, ID or type. It centers the current
match at readable size and highlights its direct connections. Use the arrows
to step through matches or the linked name to open the resource. Clearing
the search or resetting the view restores automatic fitting. An empty scope
keeps the implicit resource and topology options
available while hiding the canvas and zoom controls.

On `/environment`, the map, counts and deployment details refresh together.
Recent activity loads independently. Each section can retry a failed load
without clearing the other. The map shares its finder, zoom and reset controls
with the resource graph. Find on map searches visible labels, types, resource
IDs, service IDs and replica group IDs. Switching layers keeps the current
match if it remains visible. Otherwise the first remaining match takes focus.
Up to twelve significant relationships are available on demand. On phones
the summary uses compact rows. Revisions, deployment history, replica groups,
current deployments and reconciliation records switch to labeled fields in
narrow panels and retain comparison columns when space permits.

In the full inventory, resolved addresses and copy commands sit beside the
resource identity. When the list has 48rem or less available, addresses move
below the identity and long names wrap. Child connectors stay aligned with
the identity even when a resource has multiple mappings.

On short screens and phones, inventory filters and results scroll together.
The footer stays separate so commands remain reachable in long lists. The
drawer pins its heading and close button while the list scrolls. On taller
desktop layouts only the results scroll within the available space.

Compact rows reveal the primary start/stop command and an overflow action menu
on hover or keyboard focus; touch layouts expose those controls directly.
Escape dismisses the active menu first. The shell delegates menu dismissal
and focus handling to Fluent so the next row or Configuration menu can open
without losing the Blazor session.
Capabilities are fetched in a batch, not once per rendered row.

The ordinary shell navigation remains intact. Observability, Logs, Traces,
Settings, and other product areas still open their standalone pages. The
workspace reuses their content components; it does not wrap every shell page.

## Layout and navigation

Pane navigation places Dashboard first, then resource-specific provider panes and
composed extension panes, followed by shared operational views (Logs, Traces and
applicable Activity, Health, Monitoring and Usage views). Configuration is last.
Provider ordering is retained within each set; overrides of shared operational
view IDs remain in the shared set.

Storage status, volume inventories and status, application storage attachments,
and DNS name mappings are operational panes. Storage setup editors remain in
Configuration. Configuration Store Values and Secrets Vault Secrets/Certificates
use pane-local Save commands rather than the configuration Apply workflow.

The DNS zone's Name mappings pane and Configuration DNS share the same
responsive inventory. A zone lists its own mappings. A target resource lists
only names directed to it. Search covers hosts, resources, endpoints,
exposure and providers. The status filter matches both mapping conflicts and
publication state, since a published name can also have a conflict. Filtering
precedes paging. The hostname opens the mapping resource, the target links to
its resource when available from the zone, and the mapped HTTP or HTTPS address
opens separately. A computed address does not establish that DNS publication
succeeded. Add name mapping stays in Configuration.

Compact density is the default; Comfortable is a persisted user preference.
Inventory search filters the list without changing the selected resource or
signal scope. Active search and filter criteria remain visible as individually
removable summaries when the filter area is closed, in both the full inventory
and compact side list. Empty search results offer a direct Clear filters action.
With filters active the Resources heading shows matches out of the visible
inventory. Group counts include only direct matches. A search reveals matching
descendants and keeps their parents visible for context. Collapsing a branch
during search affects only that query. Clearing the search restores the
previous tree expansion. The All resources link shows the inventory total.
Full inventory rows preview two tags, or one when the name column is narrow.
The count shows how many tags are hidden. The resource header opens
the full Tags and labels panel.
The side list keeps short numeric suffixes visible when a name is truncated,
so numbered replicas remain distinguishable. Hover or keyboard focus reveals
actions alongside the status. On touch screens a single Start or Stop action
stays visible. When multiple commands are available the side list groups
them under More actions, keeping the primary command visible during transitions.
Display preferences can hide a resource from the list without
blocking its authorized detail links; a directly selected hidden resource stays
in its dashboard relationship diagram and is labeled as outside the list filter. The list and content scroll independently. On narrow screens,
Resources toggles the inventory drawer; the selected scope remains labeled.

The Tags and labels panel shows full tag values and keeps system labels in a
read-only disclosure. More than eight tags or six labels activate independent
search and paging. Filtering tags changes only the visible pills. Editing and
saving still operate on the full draft. Each system label retains a copy action.

The default root landing opens the system dashboard unless a host has configured
another start route. The Resources menu opens the full inventory. The previous inventory preview and home overview are
replaced by this experience.

| Target | Route |
| --- | --- |
| Full inventory | `/resources` |
| System dashboard | `/resources?operation=dashboard` |
| Resource dashboard | `/resources/{escaped-resource-id}` |
| Resource logs/traces | `/resources/{escaped-resource-id}/logs` and `/resources/{escaped-resource-id}/traces` |
| System logs/traces inside Resources | `/resources?operation=logs` and `/resources?operation=traces` |
| Resource configuration | `/resources/{escaped-resource-id}/configuration` when supported; `/overview` provides detailed generic information otherwise |
| Contributed operational pane | Resource view route, or a composed pane selected by `pane=<section-id>` on the dashboard route |

Stable resource IDs identify selections. Display names are labels, never
addresses. Resource-scoped log and trace views retain their existing source and
correlation query parameters. Switching resources retains the active standard
investigation pane and compatible time query parameters, resetting source and
trace-specific filters. Browser navigation reconstructs scope from the URL.

Configuration retains provider forms, Apply/Cancel behavior, and its grouped
navigation. Standard operational tabs and explicitly classified custom tabs
appear in workspace navigation instead of configuration navigation. Editing
form fields with an apply handler prompts before leaving with unsaved changes.

## Dashboards

Status widgets identify lifecycle and health separately, and use readable
management labels. The resource Status widget keeps check links beside health
on wide cards and below it on narrow cards. Active failures show a two-line
preview with a link to Activity for investigation. Configuration retains the
longer failure summary. System totals use the shared inline metric summary pattern.
Below lifecycle totals, the system Status widget groups visible resources with
configured or observed checks by health. Each nonempty count opens the shared
Health page with an initial `status` filter (`unhealthy`, `unknown`, `pending`
or `healthy`). Pending means no summary is available. The Health page summary
still describes the whole inventory and its filters can be changed independently.
Loading or failed inventory without a snapshot does not appear as a zero total;
retained counts remain visible during refresh, with a stale-inventory notice if
refresh fails. Resource type labels in dashboard status, relationship
tooltips, inventory, and resource icons use the registered type display name,
falling back to the resource kind when no display name is available.

Needs attention uses the inventory's alert rules and its bounded recent event
history. It includes active operation failures, unhealthy resources, passing
checks on non-running resources, and degraded or unknown lifecycle states.
The resource name opens its dashboard. The shared resource list keeps the
lifecycle state alongside the name and puts health and failure details on a
separate line. The failure title opens Activity.
Health and lifecycle are separate, so a running resource can be unhealthy.
Needs attention and resource status use `ResourceHealthLink` to open the
resource Health pane when available. They name a single failing check and
summarize multiple failures by count. Probe URLs and response details stay
out of the link. A normal status links the check count to the same pane.
Resources without lifecycle state have no placeholder state.

Errors precede warnings. The widget shows four resources per page in a bounded,
keyboard-scrollable list. It reports loading or unavailable data before
showing an empty result. If recent events are unavailable, known health and
lifecycle issues remain visible.

There is one system dashboard and one dashboard for each resource. The overview
provides information at a glance. Specialized panes retain larger tables,
editors, diagnostic tools, and detailed investigation.

Generic defaults include lifecycle status, attention summaries, endpoints,
resource relationships, and recent activity. Resource log/trace previews are
included by default when their projected signal metadata supports them.
Users can still add available signal widgets explicitly. Previews are bounded
snapshots, not streaming log readers. Full Logs supports its existing live
sessions. Initial loads show a spinner. Background refreshes keep the last
snapshot in place and mark the preview busy. Signal and RabbitMQ overview
widgets skip overlapping polls so a slow read can finish. A resource change
cancels the pending read and clears its snapshot. Recent signal entries are ordered newest first, show dates for entries
from earlier days, and expose a full local timestamp on hover. Warning and error
entries include a severity icon and label. System activity links the resource
name to its Activity pane. Resource activity omits the repeated name. The Recent
logs widget reads up to eight distinct sources with read support and links each source
name to its Logs pane with that source selected. When several entries share one
source, its link appears once above the scrollable messages. Mixed results keep
a link on each entry, even when different streams share a display name.
Recent activity, logs and traces page through up to eight entries in groups
of three. Paging uses the current snapshot without a new provider read.
Background refreshes retain the page number while it exists. Switching resource
or signal returns to the first page. Preview footer links name the destination
pane and retain the current scope.

The Activity pane opens with event counts and recent events visible. Use
**Filters** to narrow results by event type, actor or time range. **Apply**
updates the results. Closing the controls preserves draft values, and refreshes
continue to use the applied filters. **Clear** also removes trace or span
correlation. Event rows show severity, local time to the second, the actor and
a trace link when available.

Within a resource, Logs, Traces and Metrics use the workspace heading and
resource list for selection, including links that specify the resource in the
query string. Log source and telemetry scope controls remain
available. Shared views retain the resource picker. Log and trace details
sort attributes by name. Above six entries, search names or values and page
through matches. Choosing a different log entry or span resets the search.
Log details skip blank values before counting and paging.

The shared application Configuration view shows resource properties as soon
as the resource loads. Startup dependencies resolve separately. Each visible
dependency links to its dashboard and shows its type and reported state.
Unavailable references appear last as plain text. Above five dependencies,
search by name, ID or type and filter by state. A failed inventory refresh
retains the last list only if the declared dependencies have stayed the same.
Expand Troubleshooting details for identifiers, capabilities and operations.

Configuration → Identity separates access to other resources from access to
the current resource. Each direction shows the identity and permission, with
links to the related resource's Identity view when visible. Access control
lists assigned principals with one Revoke action per permission and shows
provider effectiveness when available. Above five grants, each list has its
own search, permission filter (when multiple permissions exist) and paging.
Search by resource, principal, identity or permission within that list.
Narrow layouts keep the field labels and actions together for each grant.

Configuration → Overview separates child resources from the dependency
diagram. The child list follows resource visibility settings and links to
each child. Above five children, search by name, ID or resource type and
filter by lifecycle state. The SQL Server dashboard uses the same rows
for its five-database preview, ordered by which databases need attention.

The resource list, Endpoints widget and configuration views share
`ShellEndpointAddress`. Its optional `LabelContent` groups an endpoint name,
exposure and tunnel details above the address beside a single copy button.
The inventory and Configuration → Overview preview two observed addresses.
Expand the preview to see the rest. On narrow screens inventory addresses move
below the resource name, and the state and type can wrap independently.
The dashboard widget pages through three entries at a time, including
unresolved endpoints after observed addresses. Separate forwarding sources
remain distinct even when they share an address and target.
The widget links to Configuration → Endpoints when available. Overview links
to the full endpoint, exposure and DNS inventories.
HTTP and HTTPS links open in a separate tab.
Other protocols stay selectable as text. The list shortens long addresses
and Configuration wraps them. The dashboard previews long addresses with
their scheme, host and explicit port. When several destinations would have
the same preview, the widget includes a distinguishing final path segment
or shows the full address. This comparison covers all pages of the widget.
Use **Show full address** to reveal
the path and query in place. Opening a web link or copying any address
always uses the complete target. The row confirms a successful copy or
reveals the full address for manual copying if clipboard access fails.

Configuration → Endpoints shows mapped addresses first, including the target
endpoint, exposure, topology and provider. A separate inventory lists all
declared endpoints, including those without an address. Each inventory has
independent search, exposure filtering and paging above five rows.

On either side of a connection, network mappings show source and target
endpoints alongside matching addresses. Load-balancer routes show the
entrypoint, protocol, host and path or TCP port, and destination. Follow
the linked network, gateway or target to inspect the other resource.
Above five rows, search mappings by address or endpoint and filter by
provider, or search routes by match or destination and filter by protocol.
Both inventories share one network read. The panel retains
its last successful snapshot on refresh failure and offers a local retry.
Networking diagnostics appear here. Overview retains all resource diagnostics.
Overview, Endpoints and Storage status show errors first and group repeated
diagnostics by severity and title. Above five messages, search by title or
message and filter by severity. These controls are independent of any route
or mapping filters on the page.

For applications with several endpoints, choose a target under Application
exposure. DNS, load-balancer and eligible development tunnel links all use
that selection. It defaults to the first HTTP endpoint, falling back to the
first endpoint. Refresh keeps the selected name while it still exists.
Changing resources resets it. TCP targets request a TCP load-balancer route.
Development tunnel setup appears for eligible, unmapped HTTP or HTTPS targets
when the provider is available. These links open setup without applying changes.

Recent traces uses the same grouping and newest-first ordering as the Traces
pane. It shows up to eight distinct requests from the latest 200 spans in
scope. Each row gives the operation, start time, visible span count and elapsed
duration. A failed entry span shows Error. A failure below a successful entry
shows Needs attention. These summaries cover the visible window, which may
contain only part of a trace. Opening a resource preview keeps the resource
selected and requests the exact trace across permitted services. The preview
has bounded, keyboard-accessible scrolling and wraps long messages and trace names.
Both the widget and the Traces list open flagged requests at the failed entry
span or, if the entry succeeded, the earliest visible failed span by start time.
The surrounding waterfall remains available for context.

Recent logs and Recent activity show a **Trace** link for entries with a
trace ID when the viewer can read traces. The link carries the span ID when
available. Resource dashboards open their own Traces pane, and the system
dashboard opens the shared trace explorer. Source links still open the log
stream or resource activity. These links use IDs already present on entries
and do not fetch trace data while rendering the logs and activity widgets.

Recent logs and Recent activity preview the first nonblank line of each
message, up to 110 text elements. **Full message** opens a selectable,
scrollable snapshot with the original line breaks. Dashboard refreshes do
not replace the open message. Short entries appear without an extra button.

RabbitMQ contributes a default type-specific widget showing ready and
unacknowledged messages, consumers, message-rate diagrams, and queue-depth
bars. When queues have ready messages and zero consumers, the widget links
directly to those queues in Broker status. Topology remains a separate pane. The broker
widget uses the existing `IRabbitMQBrokerDashboardProvider`; split UI hosts
need a working provider adapter, just as the detailed RabbitMQ pane does. An
unconfigured provider displays unavailable data rather than fabricated values.

The RabbitMQ Broker pane reads endpoint contracts and mappings from the
resource snapshot. The AMQP summary prefers the endpoint named `amqp`, then
the first AMQP or AMQPS endpoint by name. Management uses the endpoint named
`management`. Both appear first in the inventory, which lists all distinct
mapped addresses per contract. Addresses can be copied and HTTP(S) links open
in a new tab. Above five endpoints, search by name, protocol, port, exposure
or address and filter by protocol when several are available. Expand
**CloudShell management** for access reconciliation and credential guidance.

The generic relationship widget shows declared dependencies, parentage, and
ownership, filtered to visible authorized resources. It refreshes lifecycle
state with inventory, preserves positions on status-only updates, and uses
clickable nodes to select resources. The system preview pages through five directed
relationships at a time, grouped by target and kind within each page. The
pager counts relationships, including distinct kinds between the same two
resources. Each group links its sources to one target with a labeled arrow
that points down in narrow widgets. Isolated resources remain available in
the full graph. In narrow widgets with paging, the graph icon opens the full
graph alongside the page controls. A resource dashboard
pages through direct relationships in groups of three, keeping the selected
resource on every page. The pager counts related resources only. Use the
telemetry service map for observed traffic.

## Customization precedence and storage

Effective layout precedence is:

1. User's saved layout for this resource (or the system dashboard).
2. Organization's saved layout for this resource (or the system dashboard).
3. Resource-type/host defaults, falling back to applicable extension defaults.

For extension defaults, the next single-column widget fills an open spot
before a full-width widget. For example, on a container app, Recent activity
sits beside Endpoints above Relationships. The same reading order applies
when the cards stack. Explicit host, organization and personal layouts keep
their specified order, including intentional gaps.

Choose **Edit dashboard** to add, remove, drag or reorder widgets with the
arrow buttons. While editing, compact cards show widget icons, names and
column spans. Live content returns on Save or Cancel. Added widgets stay checked in the catalog until editing ends
or a layout preset is selected. The grid uses the available panel width and
stacks widgets when the resource list leaves too little room for two columns.

**Save** stores your personal layout. **Cancel** discards your draft.
Expand **Layout defaults** to choose how this dashboard is managed.

- **Use organization defaults** previews the shared layout. Save removes your
  personal override so future organization changes apply. Editing the preview
  before saving creates a personal layout instead.
- **Restore built-in layout** loads the host or extension defaults as a draft.
- **Publish for organization** immediately updates the shared default for this
  dashboard. It requires `shell.configure` in the UI and shared settings service.
  Existing personal overrides remain intact. Cancel cannot undo publication.
  Open sessions read new shared defaults when the dashboard is next loaded.

`OperationsDashboardOptions`, bound from `Shell:Dashboards`, optionally defines
`ResourceTypes` (a dictionary of type IDs to ordered section-ID arrays) and
`System` (an ordered section-ID array). Without explicit host defaults, sections
marked `operations.default=true` form the defaults for each applicable type.

Personal layouts use `ICloudShellUserSettingsProvider` and its configured
local or remote backing store. `IOrganizationDashboardSettings` is a replaceable
UI-host service; the built-in implementation writes
`Data/organization-dashboards.json` under the UI content root, with permission
checks, serialized access, and atomic replacement. Organization means users of
that UI deployment, not a new tenant/domain model. Multiple UI replicas need a
shared implementation of this service; the built-in file store is for one
UI-host process. No new Control Plane API or resource payload is introduced.

Keys include the UI base URI and system/resource identity; resource-instance
layouts do not transfer by display name. Layouts are versioned lists of stable
widget IDs. Empty layouts are valid, and missing/disabled contributions retain
an unavailable placeholder so the saved ordering can recover. Invalid data
falls back to defaults with a message; save failures retain the draft. Saved
layouts contain no telemetry, executable code, or credentials.

## Extension contract (preview)

`OperationsWorkspaceIds.Page`, `.Widgets`, and `.Panes` expose normal CoreShell
section outlets. There is no separate widget registry. Contributions use
`AddCoreShellModule`, `ExtendSections`, and `AddSection<TComponent>`; normal
CoreShell authorization requirements apply.

```csharp
module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Widgets)
    .AddSection<MySummary>(
        CoreShellSectionId.Create(OperationsWorkspaceIds.Widgets, "my-summary"),
        "My summary", 25,
        new Dictionary<string, string>
        {
            [OperationsWorkspaceIds.Scope] = "resource",
            [OperationsWorkspaceIds.ResourceType] = "my.resource-type",
            [OperationsWorkspaceIds.Icon] = "metrics",
            [OperationsWorkspaceIds.DefaultWidget] = "true"
        });
```

Use `OperationsWorkspaceIds.Panes` for a detailed custom pane. Register the
widget and pane separately so the dashboard can show a short summary. Pass the
same `CoreShellSectionId` used for pane registration to
`OperationsNavigation.CustomPane(Context.ResourceId, sectionId)` as the
`Href` of a `FluentAnchor`. This builds the same link as the shell navigation,
including system scope when the resource ID is null. The destination still
checks pane availability for the selected scope.

The [Resource Host sample](../samples/CloudShell.ResourceHost/README.md)
uses an inline `SummaryMetricGrid` for counts and `ResourcePanel` with
`ResourceDetails` for the operational pane. It resolves dependency links
against the visible inventory and omits unavailable names and IDs.

Available metadata includes the following options.

| Attribute | Meaning |
| --- | --- |
| `operations.icon` | Semantic icon name for the widget heading or pane link |
| `operations.scope` | `system`, `resource`, or `both` (default) |
| `operations.resource-type` | Optional exact resource type filter |
| `operations.default` | Include the widget in applicable default layouts |
| `operations.wide` | Request the full dashboard grid width |
| `operations.signal` | Built-in default gating for `logs` or `traces` |

Components receive the public cascading `OperationsWorkspaceContext`: selected
resource, visible inventory, health summaries, scope ID, freshness/loading
state, label function, and dashboard navigation helper. Treat it as a UI
projection, not a data authorization boundary. Use public domain managers for
data/actions; provider runtime and internal stores remain behind their existing
contracts. Use cancellation and bounded queries, and discard stale results on
scope changes. Widget/pane error boundaries isolate rendering failures.

Existing Resource Manager UI integrations can pass `isOperational: true` to
`AddResourceTab<TComponent>`. This is represented by
`ResourceTabContribution.IsOperational`. Standard Logs, Traces, Metrics,
Monitoring, Health, Activity, and Usage are operational automatically.
Configuration, environment, identity, and resource editing remain configuration
views. The `dashboard` public route segment is reserved for the customizable
overview; custom detail panels need their own identifier. RabbitMQ's old
`dashboard` detail route is now `broker-status`.

The resource-host sample contributes both a type-specific default widget and
an operational pane through these public outlets. Built-in RabbitMQ uses the
same widget path. CoreShell stays resource-neutral: the context, scope metadata,
and operational classification belong to CloudShell's Resource Manager UI.

## Parity and limits

- Combined/split hosts use the same inventory, log, trace, event, and health
  managers. Providers/SDKs/launchers supply normal resource projections; no
  dashboard metadata enters `ResourceDefinition` or exported templates.
- C#, TypeScript, Java, YAML, and other authoring paths receive equivalent
  dashboards from resource type/capability projection.
- Action buttons honor read-only mode and manager action capabilities; the
  Control Plane validates again on execution. Dependency conflicts retain
  their domain behavior.
- Inventory polling is every five seconds. Signal previews are bounded and
  refreshed from the workspace, with cancellation on scope changes/disposal.
  Large-graph virtualization and retained diagram zoom/pan are future work.
- Graph width is responsive and contributed widgets may request full width.
  Dashboard cards use shared rounded surfaces with shadows and faint borders
  in light mode, contrasting colors in dark mode, and no header dividers. Edit mode supports pointer drag handles
  (including touch) over a visible grid, with highlighted before/after drop
  targets. Drops reorder the draft; Save persists and Cancel restores the
  saved order. Keyboard users retain the Move earlier/later buttons.
  Widget widths still come from contributions; freeform positioning, resizing,
  and user-specific widget size editing are not included.
- Multiple named dashboards, organization tenants, shared-layout revision
  history, and cross-UI-host organization storage are not built in.
- Existing specialized provider adapters retain their existing split-host
  limitations; the widget layer does not introduce a new provider data API.

### Inventory hierarchy and Resource Groups

The list defaults to **Resource hierarchy**, nesting provider-projected
`ParentResourceId` relationships with indentation, disclosure buttons, and
visible child counts. Expanding a parent does not select it; selecting any row
keeps the active operational pane. Collapse state survives inventory refreshes.
Filtering reveals matching descendants and their visible ancestors. A missing
or unauthorized parent never hides an otherwise readable child or discloses the
parent's identity; malformed cycles render each visible resource at most once.

**Resource groups** is an optional list presentation. It adds named sections
from Control Plane group membership, retaining parent/child nesting within each
section. Children assigned to a different group from their parent appear at the
root of their own section. Resource Groups are organizational containers;
provider sub-resources remain resources and retain their own operations panes.
Group presentation and branch collapse are local to the current workspace visit.

Each nonempty inventory refresh reads the Control Plane group list once. The
workspace uses direct memberships for resources in the current inventory and
asks the manager to resolve children without direct assignments and resources
with conflicting memberships. Only rows with actions need operation capability
checks.

The inventory expand/collapse icon preserves the previous scoped pane when
returning from the full list. Resource logs, traces, and metrics use the shared
explorers even when a provider does not contribute a corresponding view tab.

Resource dashboards render `ResourceRelationshipDiagram`, a static component
using the full resource graph's shared node-card, edge, and arrow styles plus
provider-aware resource icons and lifecycle indicators. Dependencies, parent,
and owner links retain distinct line patterns. At 540 CSS pixels of available space and above,
the diagram uses fixed-size cards with two-line labels. Narrower widgets group
links by relationship to keep names, icons and lifecycle indicators visible
without horizontal scrolling. The full graph remains available for exploration.

Opening a child resource reveals its visible ancestors. Collapsing a branch
containing the selected resource retains an accent marker on that branch;
refreshing data does not force it open again. Loading inventory no longer briefly
shows a misleading “No matching resources” message.

The shared operations header owns the resource icon, kind, and display name across panes. Configuration retains its command bar (including lifecycle, logs, delete, close, and apply), without repeating the resource heading.

Switching resources preserves configuration mode or an operational provider tab when the target supports it; otherwise the workspace returns to the target dashboard. Logs, traces, metrics, and time-range query filters continue across resource scopes.

Resource headings use the registered resource type's display name, falling back
to the resource kind when no type contribution is available. Navigating to a
different resource or pane resets the content scroller; background refreshes
preserve the current reading position.

### Provider configuration views and operations panes

UI extensions should use `AddResourceConfigurationView<TComponent>` for resource
configuration (including custom tabs, groups, icons and optional Apply behavior)
and `AddResourceOperationsPane<TComponent>` for inspection surfaces
alongside Logs and Traces. Both retain the existing `ResourceViewId` route and
component `ResourceId` parameter contract. Operations panes do not expose the
configuration Apply button. `AddResourceTab` remains available for older extensions;
its `isOperational` flag maps to the same contribution model. Standard operational
view IDs retain their existing automatic classification.

RabbitMQ Broker, Broker status and Topology, and SQL Server Databases are operations
panes. Device Registry Devices (including identity operations and twin editing), Event
Broker Streams, and Container Application Deployment, Revisions, Scale and replicas,
and Monitoring also use operations panes. Their existing routes and provider manager
contracts are preserved. Secrets and certificates have dedicated operations panes.
Enrollment profiles, Environment and storage setup remain configuration views. Operational
commands belong in the relevant resource-specific operations pane; configuration
tabs own setup and editing, while dashboard widgets summarize and link to panes.
These UI commands invoke existing authorized domain actions rather than defining
new resource actions in the UI layer. For example, a queue inspection pane owns
Clear queue beside message counts and consumer information; the dashboard links
to that pane, and configuration tabs retain queue settings. Destructive operations
require an explicit confirmation describing their effect. Pane
icons inherit the selected link foreground in both themes.

Container application summaries adapt to the available pane width. Long revision
identifiers occupy a separate row; scale and routing forms stay bounded on wide
screens. The image deployment form uses the shared bounded FormPanel and Fluent
field labels; unchanged image/capacity is neutral information, with Deploy disabled.
Replica tables combine identity and occupant information, and container
names with their host, retaining readable columns with local horizontal scrolling
on narrow screens. These layouts use the shared light/dark surface tokens.
Replica monitoring keeps lifecycle and collection status separate, labels received
and sent traffic, and explicitly describes aggregate values as collected readings
only. Missing readings remain unavailable rather than being presented as zero; the
running count includes only replicas whose lifecycle state is Running. Container monitoring
shows a local loading state during the initial lookup and retains the last complete
snapshot while refreshing. A failed refresh displays a generic retry message with
staleness context instead of clearing readings or failing the whole view. Resource
selection changes discard the previous snapshot and ignore late responses from the
previous selection.

Container revision history distinguishes recorded deployment state from observed
replica resources. Replica presence alone does not establish an active deployment;
only explicit Running states contribute to the running count. Missing revision IDs
and provisioning actors remain unrecorded. Initial loads and failed history reads
show local loading/retry feedback rather than a misleading empty history.

Event Broker Streams shows projected protocol names and mapped endpoint links;
it does not infer event formats or capabilities from protocol names. Retained
stream counters use culture-aware digit grouping. Tables wrap long names and
scroll within narrow panes. Hosts without a built-in token issuer show a stream
access unavailable message when authentication is enabled; authentication-disabled
development hosts can query their broker without issuing a token. Resource read
permission checks still apply.

Device Registry enrollment policies and profiles use bounded detail sections.
Subjects, required claims, certificates, and grants appear as individual list
entries; labels stack above values when the available pane is narrow, including
when resource and configuration navigation occupy part of a desktop viewport.
Profile surfaces use the shared inset color in both themes and do not behave
like clickable rows.

Dashboard widgets continue to use the CoreShell widgets outlet and resource-type
metadata, so defaults and per-resource user/organization customization share one
layout mechanism. SQL Server contributes a default Databases widget: visible
registered databases, counts by reported state, a five-item preview and a link to
the full Databases pane. The preview prioritizes Degraded, then Unknown, then
Starting or Stopping. A missing state stays distinct from a reported Unknown.
Parent, owner and dependency relationships are recognized,
with duplicate registrations counted once. The widget uses the authorized inventory
in `OperationsWorkspaceContext`; it does not query SQL or claim SQL performance or
health from resource lifecycle state. RabbitMQ retains its provider-backed message
rates and queue-depth widget, with an explicit unavailable state for failed reads.

Container apps contribute a default Capacity widget beside Status. It shows
requested, assigned and running counts, highlights replica repair problems,
and links to Scale and replicas and Monitoring. It appears on the parent app
only. Saved custom layouts keep their widget selection. Use Edit dashboard
to add Capacity to an existing layout.

These are WebUI contribution changes, not new resource types or Control Plane API
contracts. Remote clients, launchers and language SDKs need no new transport fields.
Providers remain responsible for operational data and diagnostics; UI components
must not expose credentials. Layout persistence uses the existing dashboard store.
Live SQL performance telemetry remains a future provider capability.

Operations-pane components own their headings and panel composition by default
(`ResourceTabContribution.OwnsLayout`). This avoids repeated headings and nested
outer cards when migrating existing provider views. Pass `ownsLayout: false` to
`AddResourceOperationsPane` for a simple component that needs shell framing.
Configuration views and legacy tab contributions retain shell framing by default.
Provider widgets with isolated CSS must include `ProviderStyles` so direct entry
and navigation from another provider both load their scoped styles.

Use the shared `ResourcePanel` for recurring tab sections instead of hand-styling
headings, action rows, and surfaces. Container monitoring and RabbitMQ Broker
status/Topology use this component. Broker counters use `SummaryMetricGrid` and
`SummaryMetricCard`; observation timestamps are supporting text rather than
metric tiles. Provider styling remains only for specialized chart and table needs.
Dashboard counters can use `SummaryMetricGrid Inline="true"` with compact metric
cards, as RabbitMQ and SQL Server do, to avoid nesting decorative surfaces.
The [extension authoring patterns](extensions.md#building-consistent-resource-views-without-custom-styling)
show how to compose these with Fluent controls without custom CSS.

For searchable lists, place `ResourceInventoryFilters` in the actions of a
`ResourcePanel`. Bind `Search` and `Filter`, supply accessible labels and pass
the available display strings through `Options`. The value `all` clears the
category filter. The control keeps a selected option available when a refresh
removes the last matching item. Apply both filters before using `ResourcePager`
and reset the page when either changes. SQL Server and Device Registry use this
pattern for database state, device presence and enrollment profile kind.

The application Storage pane shows the workload-wide mount status once in
the summary. Volume dependencies without a mount target are separate from
read-only and read/write mounts. Search matches volume names and IDs, mount
names and paths. Filtering precedes paging, with usage previews for up to five
visible entries. Each preview retains its current reading during refresh and
discards late results after a change of volume.

The storage provider's Volumes pane lists owned volumes and links to visible
consumers. **With mounts** means at least one configured mount references the
volume. The activity summary applies to the whole workload. **Dependency only**
means a resource references the volume without a configured mount. **Unused**
means no consumer was found in the visible inventory. Search covers volume
names, IDs, subpaths, consumers and mount details. The pane loads usage for
the five visible rows at most and keeps the configured limit visible even
when monitoring is unavailable. A failed refresh offers a local retry and
keeps the previous inventory only for the same storage resource.

Storage status links to that inventory and uses the larger of the reported
volume count and visible owned volumes. Volume status separates configured
limits from usage readings. Its Consumers panel pages five resources at a
time and shows the workload-wide mount status once per consumer. It uses
the same lookup as Volumes. A catalog failure leaves volume details available
and offers Retry within Consumers.

The read-only Environment view uses the same filters for variable name and
source. It searches names only, shows ten rows per page and resets filters when
the resource changes. The value column links resolved references to their
resources. Incomplete references stay unlinked. Telemetry, service connection
and credential hints appear under the variable name. Sensitive literal names
such as `API_KEY`, `PRIVATE_KEY` and `CONNECTION_STRING` trigger display masking.
Use secret references for credentials. Name-based masking cannot identify
sensitive content stored under arbitrary names.

Use `ResourceViewSelector` for a small set of related views within one pane.
Bind `@bind-Value` to an enum and supply an `AriaLabel` for the group. Optional
`Label` and `Count` functions provide display names and counts per choice.
Return a null count to omit it. RabbitMQ uses this pattern for Broker status
and Topology so users can switch views without losing their search.

Widget headers render a decorative Fluent icon before the title. Widget and custom pane
contributions choose a semantic icon name through `OperationsWorkspaceIds.Icon` (`operations.icon`);
the shell supplies a fallback icon when omitted. Icons inherit the title color
for light/dark contrast, do not imply a separate action, and are hidden from
assistive technology because the adjacent title provides the accessible name.

### Compact shell controls

On compact shell widths (up to 56.25rem), notifications and quick settings sit
on the right of the header, with the navigation toggle on the left. The active
environment replaces the mobile brand subtitle and is labeled in the main menu.
The separate environment row is omitted. Quick settings includes language,
color scheme, density and a link to the complete Settings page.

`ShellHeaderTools` stays mounted across viewport changes so an open flyout
keeps its state and keyboard focus. Both panels use the same viewport bounds,
`ShellFlyoutHeader` and `--cloudshell-flyout-*` tokens. Short screens scroll
inside the panel. Opening one flyout dismisses the other.
Both dismiss on outside click or completed navigation. Explicit close and Escape
return focus to the owning trigger; switching flyouts or navigating does not
return focus to the dismissed panel's trigger.

The shell reserves desktop header space through CSS as soon as the viewport
widens. On compact screens the desktop header takes no space. The navigation
drawer starts closed when entering compact mode and the desktop sidebar
returns to its previous width when leaving it. Opening the mobile drawer
does not change the saved desktop preference.

During startup a loading indicator reserves the view strip until the router
is interactive and the first inventory request finishes. This avoids offering
temporary links while provider panes are still being resolved. Background
refreshes leave navigation available.

The resource header keeps the identity and actions together when they fit.
Long names wrap beside the actions when space permits. On phones the actions
can move together to a second row. The tag preview uses a single row capped
at 32rem so long values cannot push the controls down. When the
header has at most 54rem of usable width, tags, inventory visibility and
refresh use icons with accessible names and hints. The tag count replaces
inline pills, which remain available in the [tags panel](resource-metadata.md).
Density is controlled in Quick settings.

On screens up to 40rem tall, the resource heading, tag editor and active pane
share one scroll area. The view switcher stays accessible as content scrolls.
Successful navigation returns the pane to the top and preserves the inventory
scroll position. The refresh timestamp remains visible text. Only refresh
failures and filter warnings use live status announcements in this row.

At viewport widths up to 760px, Show resources opens a drawer and disables
interaction with the resource pane behind it. Tap the shaded area, choose
Hide resources, or press Escape to return focus to Show resources. An open
grouping dropdown handles Escape first. Selecting a resource closes the drawer
after navigation succeeds and keeps the inventory filters. Returning to a
wider window restores the previous desktop sidebar visibility.

### Large-screen panel layout

On screens up to 760px wide, a compact picker shows the current resource view.
It opens with focus on the active link and scrolls on short screens. Arrow
keys, Home and End move focus. Escape returns focus to the trigger.
On larger screens, the same menu appears whenever the links exceed the width
of the resource pane. The full row returns when it fits again, including after
hiding the inventory. Resizing preserves the selected view. Desktop links and the
compact menu use the same ordered list, including contributed views and
Configuration. A Dashboard icon shortcut sits beside the menu, and menu items
use the same icons as desktop links. Both navigate through the existing routes and unsaved-change
guards; cancelling navigation retains the current view label and form data.

Configuration commands and startup notices align with the combined width of
the section navigation and content panel. At command widths up to 38rem,
Logs and Close use icons with accessible names and tooltips. Delete switches
to an icon at 29rem and Apply at 25rem. Delete still opens a confirmation.
The shared resource header identifies the resource type. The compact view
selector displays the current section, so its repeated heading is visually
hidden and remains available to screen readers.
The section list uses the same [responsive selector as
Settings](extensions.md#building-consistent-resource-views-without-custom-styling)
when space is limited.

Dashboards remain left-aligned and bounded by `--cloudshell-panel-content-width`
(90rem). Resource tab panels use the separate `--cloudshell-tab-content-width`
token (72rem), keeping summaries, charts, and controls closer together on large
monitors without changing the dashboard grid. Contributed provider panes and
providers using the content-only tabbed layout receive the same narrower bound.
Tables scroll inside their panel when necessary. Inventory, logs, and traces
retain their available workspace width. Provider charts should size their height
from their content rather than scaling vertically with screen width. RabbitMQ
throughput uses a fixed plotting height; queue depth grows with queue rows and
stacks labels and counters on narrow screens. Full queue names and counters are
available in chart tooltips. These layout rules apply equally to both themes.

Configuration Store values and Secrets Vault secret/certificate editors use a
72rem form limit. Secret fields reflow into two columns when the pane is narrow
and one column on small screens; this follows the pane width, including space
occupied by resource navigation. Certificate records have individual inset
surfaces to keep fields and commands associated with the correct record.

Use `ResourceEditorList<TItem>` inside `ResourceEditorSection` for editable
collections. Keep the complete draft list and a `ResourceEditorListState<TItem>`
in the parent. Key each row by its draft object and supply only a public name
to the search selector. Pass dirty and busy state from the editor. Matching
objects stay visible during renames. Call `Refresh()` after replacing drafts,
`Filter(null)` on resource changes and `Reveal(index)` for new or invalid
entries. Save and validate the full draft list. Paging limits rendered controls
and leaves provider reads and writes unchanged.

RabbitMQ topology uses three view buttons with matching counts, a shared
search and a paged table. On phones, stacked `ResourceTable` fields marked
`text-cell` put the label above long values such as routing keys and binding
properties. Short counters and flags keep side-by-side labels and values.
The shared `ResourcePager` provides larger previous and next targets for touch.
The resource-host design preview supplies matching dashboard and topology data
for UI verification without connecting to a broker.

Device Registry keeps the base enrollment policy visible while operators search
profile names, subjects, prefixes, granted permissions and target resources.
Profiles retain their configured order, four per page, with two cards per row
when the configuration pane has room. Changing registries resets the filters.

Device inventory groups operating system and architecture under Platform and keeps
enrollment time in device details. Dense columns scroll within their card at narrow
widths. Device details use the shared 72rem form limit. Desired and reported
state stack when the details area is 56rem wide or narrower. Properties and
Claims follow the same layout. Each has independent search and paging above
six entries. Filtering leaves the desired-state editor in place.

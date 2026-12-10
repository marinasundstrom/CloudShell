# UI Structure and Component Organization

CloudShell UI should be built from named, maintainable components without
turning every local fragment into a global abstraction.

This document defines the default rules for structuring Blazor UI, organizing
component files, and deciding when a component belongs next to a view, inside a
feature area, or in a shared component package.

## Principles

- Prefer Fluent UI components for standard controls, commands, form fields,
  anchors, menus, checkboxes, selectors, and other established UI primitives.
- Create CloudShell components for distinct CloudShell layout elements,
  resource representations, status summaries, cards, grids, selectors, and
  repeated view patterns.
- Give custom components domain or presentation names that describe what they
  are, not just how they are styled.
- Keep styles and layout logic close to the component that owns them. Prefer
  component-scoped `.razor.css` for component-owned appearance.
- Keep global CSS for application chrome, design tokens, broad page layout,
  shared reset/compatibility rules, and intentionally global utility classes.
- Do not promote a component to a shared folder only because markup is long.
  A component should be shared when it is reused, expected to be reused, or
  represents a stable CloudShell concept.

## Placement

Use the narrowest reasonable location for a component.

### View-local components

Place a component next to the page or view that consumes it when:

- it is used by only one page or view;
- it exists mainly to make that view readable;
- it depends on that view's private state or workflow;
- it is unlikely to be reused outside the feature.

For example, a helper component for one settings section should live near that
settings section until another real consumer appears.

### Feature-area components

Place a component in a feature or provider folder when:

- it is reused by several views within the same feature;
- it represents a provider-specific or feature-specific concept;
- it should not become part of the shared shell component language.

Provider-owned components should usually live under the provider feature area
or its Resource Manager UI package, such as a
`<provider-package>/<resource-type>/Pages/` folder, instead of in a global
shared folder.

### Shared shell components

The common shell infrastructure uses CoreShell as its logical boundary:
framework-neutral shell contracts and services in CoreShell, Fluent UI
presenters over those contracts, and CloudShell as the product shell that
assembles the default presenters, CloudShell-specific services, and predefined
integrations. Some Fluent presenters still live in `CloudShell.Hosting`; use
the CoreShell boundary when deciding whether a component is generic shell
infrastructure, CloudShell product UI, or Resource Manager UI.

Place a component in `CloudShell.Components` only when:

- it is reused across more than one product area, provider, or host surface;
- it is intentionally a shared CloudShell representation, such as an empty
  state, resource icon, generated list item, resource table identity, metric
  card, or resource selector;
- it does not depend on Hosting-only services or Resource Manager internals;
- it can be consumed by provider packages without creating an ownership leak.

Extension UI packages should be able to reference abstractions and stable
shared components without referencing the concrete CloudShell UI host package.
Do not place extension-facing UI contracts or generally reusable component
building blocks in `CloudShell.Hosting` merely because that is where the
current built-in shell implementation lives.

CloudShell UI should consume extension contributions through extension points
and services. Extension components can render inside shell-owned outlets, but
they should not require direct access to shell internals or host-only helper
types unless the integration package explicitly owns that adapter boundary.

Avoid making Fluent UI or the current CloudShell host implementation part of
an extension-facing contract unless the package is explicitly a Fluent
presenter package. A future dedicated CoreShell Fluent UI package can carry
the default CloudShell look and feel while the CoreShell contracts remain the
framework-neutral extension surface. Another CloudShell UI implementation
should be able to use the same public abstractions and services, then provide
its own presenters.

When the extension point is behavioral rather than visual, prefer a shared
abstraction plus an optional CloudShell UI integration package over exposing a
component as the contract. Notifications are the model case: extensions should
publish notifications through a service abstraction, while CloudShell UI owns
the toast/off-canvas presenters that render those notifications.

Place components in `CloudShell.Hosting/Components/ResourceManager` when they
are shared within Resource Manager but need hosting services, shell catalog
lookups, navigation helpers, or Resource Manager-specific context.

Place components in `CloudShell.Hosting/Components/Layout` only when they are
current shell presenter components for the built-in CloudShell host. If they
become durable shell concepts, they are candidates for a future CoreShell
presenter package rather than Resource Manager or provider-owned code.

## Component Boundaries

Custom components should own one clear responsibility:

- layout components own arrangement and spacing;
- representation components own a repeated visual shape;
- control components own interaction state and events;
- feature components own a feature-specific workflow.

Avoid components that only wrap one HTML element with a class unless the class
represents a stable CloudShell element. Prefer plain Fluent UI or semantic HTML
when there is no CloudShell concept to name.

When a component needs customization, prefer parameters and templates over
requiring callers to recreate internal markup. Use `@attributes` when the
component can safely pass through accessibility attributes, test hooks, or
normal HTML attributes to its root or primary element.

## Styling

Use component-scoped CSS when the style belongs to the component:

- card internals;
- local grid layout;
- component-specific hover/focus behavior;
- component-owned text truncation;
- icon placement inside the component.

Use global CSS only for:

- shell layout regions;
- app-wide panels and page shells;
- design tokens and color variables;
- typography rules;
- intentionally shared utility classes;
- third-party compatibility or reset styles.

If several views share the same class because they share a concept, consider
whether that concept should become a component. For example, a repeated metric
card and metric summary grid should be represented by `SummaryMetricCard` and
`SummaryMetricGrid` rather than repeated `div` markup plus global classes.
Metric cards adapt to their own available width: narrow cards omit decorative
icons and give labels, values, and descriptions the full width. This keeps
small-screen and side-panel summaries readable without hiding information.

The Environment workspace keeps its summary and map visible, with revision,
deployment, and replica tables in named expandable sections showing record
counts. This avoids stacking empty diagnostic panels while retaining access to
all detail tables. Table overflow remains local to the table container. The map
uses a bounded responsive height and initially fits its contents. Manual zoom,
pan, or node dragging leaves automatic framing until the user chooses Fit map.

## Localization

Shared layout and representation components should usually receive already
localized strings from the caller. Components that are owned by the shell or a
specific feature may inject their own localizer when they own the displayed
text.

Do not hide user-facing strings inside generic shared components unless the
component owns the wording as part of its contract.

## Refactoring Rules

Before extracting a component, ask:

1. What concept does this component name?
2. Is the component view-local, feature-local, Resource Manager-shared, or
   product-shared?
3. Does the component own styling or interaction logic that should be
   contained?
4. Can Fluent UI already express this without a CloudShell wrapper?
5. Will moving it create a dependency from a shared package back into Hosting,
   Resource Manager, or a provider?

Start local. Promote only when reuse or a stable concept justifies it.

Resource status views should reuse `ResourceStatusSummary`. Inside the operations
workspace it consumes `OperationsWorkspaceContext.GetLifecycleProgressLabel`,
which is the same localized progress resolver used by inventory rows. Pending
start, stop, restart, and pause commands take precedence over the last observed
lifecycle state until the command finishes. The explicit `LifecycleProgressLabel`
parameter remains available for views that own their own operation flow.

### Provider stylesheet ownership

Built-in provider pages with isolated CSS render `ProviderStyles` to load the
provider package stylesheet through `HeadContent`. Hosts need not hard-code
the optional provider package into the shell. Dynamic SVG descendants use
scoped `::deep` selectors. Provider charts use the shared theme-aware palette,
including darker delivery/acknowledgement colors on light surfaces.

The shared Telemetry overview exposes refresh and retry without clearing the last
successful snapshot. Initial loading and request failures do not display zero
counts or an empty-data message. Concurrent refresh requests are suppressed, and
responses arriving after navigation away are ignored.

`ShellActivityLink` adapts to its own width: secondary metadata moves below the
main text in narrow panels, including desktop side panels. Icons and navigation
remain visible; timestamps and counts are retained rather than hidden.

Shared data panels should render their structure before starting remote work.
Telemetry starts its initial fetch after the first interactive render, keeping
workspace navigation available while summary and observed-service areas show
`PanelLoadingIndicator`. Refresh retains the last successful data.
`ShellPanel` contains a `PanelErrorBoundary` so a descendant rendering or lifecycle
failure replaces only that panel with a generic retry message. Exception details
are never rendered. Expected request failures still need local loading/error
state; boundaries do not catch detached tasks or failures in a parent component.

Choose the loading scope to match the data dependency. Independent panels may
fetch concurrently and own their loading, empty, error, and retry states. A page
whose sections require one coherent snapshot may load them together with a
single indicator. Keep stable headings and navigation available in either case,
avoid showing empty or zero-valued results before loading succeeds, and retain
previous results during refresh where they remain useful. Do not start remote
work in prerender when it would delay the shell; start after interactive render
or use streaming when server rendering is required. Error boundaries complement
request handling; they are not a replacement for it.

Dashboard contributions are activated by `DashboardWidgetContent` after their
card headers and layout have rendered. Each widget has its own rendering boundary
and retry action, so slow or failing descendants do not replace sibling cards.
This initial placeholder does not track arbitrary descendant requests: widget
authors must expose their own loading/refresh/error state (using
`PanelLoadingIndicator`) while fetching data, and provide request retry inside
the widget. Logs, traces, and activity widgets implement this pattern, retaining
the previous snapshot on refresh and clearing it when resource scope changes.
Provider widgets must be reviewed individually for equivalent request states;
the host boundary alone does not provide complete data-loading UX.

The RabbitMQ overview widget owns its broker-counter request state and retry. A
failed refresh retains the last successful counters and charts with a stale-data
notice; changing resource scope clears that snapshot. SQL Server database summary
uses the workspace inventory snapshot instead of issuing a duplicate lookup.

Usage loads its related statistics and sample data as one snapshot after initial
interactive rendering. Refresh preserves the previous snapshot, failures expose
a sanitized retry message, and changing resource or metric filters clears the
old scope and rejects late responses. Polling begins only after interactive
rendering and stops on disposal.

Usage uses a bounded 96rem workspace for both the shared page and resource views.
Trend cards shrink to the available width, and filter layout responds to the
workspace container rather than assuming a full browser-width page.

Usage trend lines contain recorded samples only. Linear extrapolations remain
available in a separate expandable estimates section, with a description of
their assumptions and limits. They must not be appended as if they were observed
data. The shared sparkline uses non-scaling strokes so wide panels do not make
lines thicker.

Usage category summaries select a primary signal and aggregate only matching
metric names and units across resources. Percentage signals are averaged, not
summed. Each card identifies its signal and aggregation so unrelated memory,
network, or storage measurements are not presented as a single total. Sample
sums remain available in detailed statistics; trend cards show latest and
average values instead of implying accumulated consumption.

Usage trend cards use `ShellPanel` and `ShellPanelHeader`, sharing panel spacing,
theme surfaces, and local rendering error recovery with other operational views.
Resource group headings wrap on narrow screens. Trend grids retain available
columns so a single chart does not stretch across a large workspace. Resource
groups sit side by side when space allows and stack on narrow containers. The All usage action appears
only in resource views or when a filter is active.

Usage detail disclosures retain native expansion markers. Detail tables use
named, keyboard-focusable scroll regions with visible focus rings, bounded
height, and sticky headings. Long values wrap within columns, and sample time
elements carry an ISO timestamp and full local date/time tooltip.

### Resource graph workspace

The resource graph heading, Table/Graph switch, Refresh command, and map share
one panel content width limit, keeping the commands aligned with the map instead
of stretching across large monitors. Its canvas has a bounded viewport-relative
height, and toolbar options wrap on narrow screens. Initial layout and Reset
view fit the visible nodes. Manual zoom or pan is preserved during refresh and
resize; Reset view restores automatic fitting. Zoom controls remain available
for inspecting details on smaller screens.

The graph renders its loading indicator before requesting resource inventory.
Inventory failures show a local Retry action; refresh failures retain the previous
graph with a warning that it may be out of date. Overlapping inventory requests
are suppressed and results arriving after disposal are ignored.

Resource, environment, and telemetry service graphs share `GraphControls` for
zoom-in, zoom-out, and Reset view. The service map uses shell theme colors and
starts with the graph fitted within the available width. Its D3 interaction layer
uses a force layout with collision spacing and supports node dragging and canvas
pan/zoom without widening the page. Connected nodes settle during dragging, as
in the resource graph. The request-path sidebar scrolls within a bounded height. Dragged
positions and manual pan/zoom survive telemetry refreshes; Reset view restores
the computed layout and fitting. Resource and environment graphs retain their
existing drag/pan behavior. The service map uses `GraphNodeCard` with the resource graph card surface, Fluent icons, and independent status dots. Migrating JavaScript graph rendering to a common node contract remains follow-up work.

Service-map connections are active when the latest observed request started within
30 seconds of the successful refresh. After that they remain visible but muted,
without flow animation, until they leave the five-minute observation window.
Connection details and SVG tooltips include the last-request age. Paused updates
or a failed refresh stop flow animation and label data as paused or out of date,
rather than inferring inactivity from unavailable telemetry. These are observed
trace timings, not a guarantee of complete traffic capture.

Active connection dash spacing encodes observed throughput: busier paths have
more frequent markers and a modestly higher travel speed. Intensity uses a
bounded logarithmic scale of calls per second over the observation window.
Animation is illustrative, not one marker per request; latency remains a separate
metric. Idle/stale states and reduced-motion preferences disable flow animation.

The service map sidebar lists the ten busiest observed service-to-service paths,
ranked by call count over the same observation window (equivalent to rate rank).
Each includes activity, last-request age, rate, errors, average and p95 latency,
and a trace link. View all dependencies selects the Dependencies tab with the complete connection list.
These paths are service pairs, not individual HTTP routes or URL endpoints.

The shared Service map workspace combines Map and Dependencies in Fluent tabs.
Graph source, loaded inventory/spans, refresh preference, and manual map positions
remain in the same component while switching tabs. Telemetry navigation and the
workspace overview expose one Service map entry. Existing `/telemetry/dependencies`
and `/observability/dependencies` links remain supported and select Dependencies
initially; both retain trace-read authorization. Embedded graph views can opt into
this navigation with `ShowWorkspaceTabs`, while existing single-view embeds remain
unchanged.

Service cards use an informational “Traces observed” cue rather than treating
received traces as proof of health or current activity. Errors remain a separate
cue. Hovering or keyboard-focusing a map card emphasizes its connected paths and
neighboring services; unrelated nodes and paths fade until focus/hover leaves.

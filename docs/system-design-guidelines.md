# System design guidelines

This document is the shared design baseline for CloudShell. Use it when adding
features, stabilizing behavior, or deciding where a concept belongs.

Architecture owns the overarching application model and conceptual boundaries;
see [CloudShell architecture](architecture.md). This document is about design:
how those concepts should shape APIs, providers, UI behavior, validation,
resource modeling, and implementation choices.

For a concept-by-concept explanation of the domain model, abstraction levels,
and API projection, see [Domain model](domain-model.md).
For canonical product and domain vocabulary, see
[CloudShell Terminology](terminology.md).
For artifact-by-artifact implementation and verification expectations, see
[Artifact implementation guidelines](artifact-implementation-guidelines.md).
For active cross-cutting boundary cleanup, see the living
[Refactoring tracker](refactoring.md).

## Product goals

CloudShell is an open, self-hosted cloud-portal platform for local
development, team-owned platform tooling, and on-premise environments.

The product should make it possible to:

- Register, group, inspect, and operate resources through a consistent shell.
- Keep the WebUI shell deployable separately from Control Plane services.
- Let trusted extensions contribute focused views, resource types, providers,
  logs, procedures, and capabilities without owning the whole application.
- Expose a domain-shaped integration model so consumers do not need to think in
  raw Web API terms.
- Design services, integration points, and APIs for product integrators and
  extension authors first, then dogfood those surfaces in built-in resources
  and samples unless there is a documented reason not to.
- Keep provider-owned configuration and platform-owned registration state
  clearly separated.

CloudShell should use established cloud-native concepts as its product
language instead of exposing any one provider's product taxonomy as the
platform model. Resource Manager should group and present capabilities by
intent and concern, such as applications, endpoints, endpoint mappings,
networks, DNS/name mappings, storage, identity, health, telemetry, lifecycle,
and diagnostics. Provider-specific objects and terms can appear where they
explain a resource or a provider-owned failure, but they should not become the
default navigation model solely because a backing platform exposes them that
way.

## Boundaries

The WebUI is the shell surface. The Control Plane owns resource inventory,
registrations, lifecycle procedures, logs, templates, and provider-backed
operational data. The durable definitions of CloudShell UI, Control Plane,
host applications, environments, capability packages, extension surfaces, and
workloads live in [CloudShell architecture](architecture.md).

UI and Control Plane are distinct applications even when they are hosted
together in one ASP.NET Core process. Resource provider registration for the
Control Plane and UI integration registration for the shell are separate
extension surfaces. They often belong to the same provider package or product
feature, but they should not be treated as one registration contract. A
provider that contributes Control Plane resource behavior is usually expected
to contribute the matching Resource Manager UI integrations as well, including
resource type registration UI, update views, tabs, detail routes, and UI
actions where the resource needs custom operations.

Shell integrations should depend on the cloud-plane client API in
`CloudShell.Abstractions`: domain managers such as `IResourceManager`,
`IResourceTemplateManager`, `ILogManager`, and `ITraceManager`, plus projected
domain entities such as `Resource`. In combined hosts these managers map
to in-process services. In split hosts they map to remote clients. UI and
extension code should not depend directly on internal Control Plane stores,
providers, or generated HTTP clients.

CloudShell uses Fluent UI Blazor for shell components. Check the
[Fluent UI Blazor documentation](https://fluentui-blazor.azurewebsites.net/)
when choosing component behavior, and use the
[Fluent regular icon catalog](https://github.com/microsoft/fluentui-system-icons/blob/main/icons_regular.md)
when selecting icon names. Prefer Fluent UI components, layout primitives, and
design tokens before adding custom shell markup or styling. Use `FluentAnchor`
for navigational links that need `Href`; use `FluentButton` for button actions
such as submit, command execution, and `OnClick` handlers. Use Fluent icons
where they clarify behavior, artifact type, or navigation target, especially
on primary commands and links to resource-owned artifacts. When CloudShell
does need custom layout or representation components, follow the component
placement, naming, and component-scoped styling rules in
[UI structure and component organization](ui-structure.md).

CloudShell's shared panel language uses rounded surfaces. In light mode,
white panels are separated primarily by soft shadows and a faint outer border;
dashboards inherit the same default background as other content panes, without
a dashboard-specific canvas color.
Dark mode retains contrasting surface colors and visually borderless panels. Use `ShellPanel` or the shared
`.panel` class; custom widget containers use `--cloudshell-panel-background`,
`--cloudshell-panel-radius`, `--cloudshell-panel-border`, and
`--cloudshell-panel-shadow`. These tokens
derive from Fluent theme colors for light and dark modes. Separate panel
headings with spacing rather than decorative rules. Keep meaningful table
separators, input outlines, focus indicators, and edit-mode drop indicators.
Selected navigation icons must inherit the link foreground so they remain
legible on an accent background.

The shared language also applies to existing pages without replacing their
workflows:

Standard third-party resource views should require no styling code. Compose
Fluent UI controls with CloudShell presentation components; put recurring
spacing, surfaces, responsive behavior, and theme decisions in those components,
not in each provider. Dashboard widgets answer immediate status questions and
link to operational tabs for depth. See the [authoring patterns](extensions.md#building-consistent-resource-views-without-custom-styling).
Extract recurring patterns into components for maintainability whether their
current consumers are built-in or third-party. A clear, reusable component may
be public from the outset; an internal-only phase is not required. Prefer proven
compositions over a parallel replacement for Fluent UI controls.

- Page canvases use `--cloudshell-page`; top-level summary, metric, and usage
  cards use the panel tokens. Nested tiles, extension cards, trace details,
  and empty states use `--cloudshell-inset-background` to separate levels.
  Provider sections and charts embedded in an existing card remain flat: no
  additional panel background, border, or shadow. Use spacing and headings
  to organize them; retain inset surfaces only for distinct supporting items.
- Hover feedback belongs to actionable links, buttons, and navigation items.
  Read-only table rows do not change background or use a pointer cursor merely
  because they contain a link or action button; those controls own their hover
  and keyboard-focus feedback. Selection remains distinct from hover.
- Compact resource navigation shows state through the shared indicator, with
  state text in the resource hover information and an accessible label. A missing
  state renders no indicator; explicitly reported Unknown and lifecycle progress
  remain distinct. Expanded inventories retain visible state text.
- Resource creation names use `ResourceIdentityFields`, which provides Fluent
  labeling and immediate value updates. Wizard validation must read the displayed
  value, retain it across steps, and keep required-value checks effective. Prefer
  the Fluent input label so the inner control has an accessible name.
- Familiar secondary commands may use icons alone when their meaning is clear.
  Supply accessible names and hover hints, retain labels for ambiguous choices,
  and do not make essential information or actions depend on hover on touch screens.
- Selection uses a restrained accent tint plus an edge marker, rather than
  another outlined box. Icon tiles use `--cloudshell-accent-subtle`; reserve
  semantic colors for resource state, health, warnings, and errors.
- Muted text is derived from the active foreground and surface, not a fixed
  gray. Semantic text colors have separate light/dark values selected by the
  shell's effective color scheme, including System mode. Check normal text
  against its actual surface for at least 4.5:1 contrast.
- Page titles are compact (1.4rem); panel headings are 1rem and subsections
  .9rem in sentence case. Uppercase is limited to navigation group labels
  and small contextual labels. Keep headings and actions usable when wrapped.
- Shared spacing tokens are .25, .5, .75, and 1rem; panel padding and corner
  radius have dedicated tokens. Shared components provide fallback geometry
  when consumed by another host.

This is inspired by Aspire's dense, glanceable surfaces while retaining
CloudShell's blue accent, primary navigation, and provider-owned content.
Specialized provider layouts and data visualizations can adopt these tokens
incrementally; do not blanket-remove meaningful table, input, or diagram
boundaries.

Internal Control Plane services can use lower-level provider and store
interfaces such as `IResourceManagerStore`, `IResourceRegistrationStore`, and
`ILogStore`. These are implementation contracts for the service process, not
the client-side integration model.

Built-in CloudShell services should not get private integration paths just
because their resource types are built in. A CloudShell-owned configuration
store, Secrets Vault, identity provisioner, load balancer, or helper service
may have a specialized resource type and provider-owned runtime, but its
identity, access grants, service API, lifecycle, diagnostics, and client
integration should use the same public abstractions available to authored
resources and third-party providers. Any exception is an architectural
shortcut and must be documented with the reason and intended replacement.

CloudShell should not reimplement common infrastructure concerns when a
well-supported package, protocol, API, or runtime component already fits the
job. Prefer established NuGet packages for common application concerns and
established container images for provider-owned service implementation details
when they reduce product risk and match the desired boundary. Reuse must still
fit CloudShell's domain model: third-party packages and containers can
implement providers or services, but they should not leak provider-native
configuration, credentials, or incidental runtime shapes into projected
resources unless those facts are stable CloudShell concepts.

Do not copy a cloud provider's legacy product boundaries as CloudShell
abstractions. Existing products are useful references for user expectations,
common affordances, and operational vocabulary, but CloudShell does not need to
preserve their backward-compatible categories. Prefer a portable abstraction
when the same concept spans several runtimes or providers, then expose the
provider-native shape as detail on provider or diagnostic surfaces when it is
material to understanding behavior.

It is acceptable to develop a capability internally first while the model is
still uncertain. When that internal surface becomes generally useful for
integrators, extension authors, or authored services, graduate it into a public
abstraction only when the platform is the right owner of the integration
contract and is ready to maintain it. Public APIs should represent platform
commitments, not incidental implementation details. Once that ownership is
clear, expose the contract with focused tests and documentation instead of
leaving equivalent logic copied across built-in services.

Public exposure and stability are separate decisions. If an API is public so
integrators can start using it, but the platform has not committed to keeping
the shape stable yet, mark it clearly as preview, experimental, or unstable in
the XML/API docs, feature documentation, proposal, or ADR. The
owner, expected change surface, and path to stability should be explicit.

## Resource model

`Resource` is the projected domain artifact. It describes what exists now:
identity, type, optional lifecycle state, endpoints, dependencies, parentage,
details, health, and provider-declared resource actions.

Resources are composition-based. Do not introduce container, executable,
project, service, or infrastructure subclasses for the projected domain entity.
Use `ResourceClass` for broad classification, `TypeId` for precise
provider/domain identity, `Attributes` for stable non-secret structural facts,
and provider-owned descriptors for execution details. The projected shape stays
uniform; providers decide how each resource class and type behaves.

Keep resource attributes boring and durable. Attribute names use lower-camel
identifiers, values are string-only for MVP, and providers must not project
secrets. Prefer flat names for resource-type-local attributes; dotted names
should be used only for intentional shared namespaces or document groups
because they affect ResourceDefinition import/export shape. Attributes are
suitable for generated details, diagnostics, filtering, and simple
orchestration hints; they are not a provider configuration schema and should
not carry structured payloads.

Resource actions are domain operations on a resource. Standard lifecycle
actions use `ResourceActionKind.Start`, `Stop`, `Pause`, and `Restart`. Custom
provider actions use stable IDs. Resource actions are not UI actions.
Use canonical action IDs from the public abstraction for standard lifecycle
actions. `Resource` may provide lookup helpers for those actions, but it
must remain a projected entity; execution is requested through
`IResourceManager`. Client API convenience methods should be manager extensions
that construct domain commands or query capabilities, not active methods on the
resource entity.

API resource responses should expose resource actions as hypermedia
affordances on the projected resource, keyed by action ID. Consumers should be
able to discover the action target and HTTP method from the response instead of
knowing route templates out of band.

Resource action capabilities are separate from resource actions. Capabilities
answer whether a resource action is currently executable and why. They combine
authorization, state, provider support, and other operational constraints.

Keep startup autostart separate from dependency autostart. Programmatic
declarations default to startup autostart unless the graph, provider, or
resource override says otherwise. UI-created resources do not autostart by
default; create flows use an explicit start-after-create option whose initial
value comes from provider policy. Dependency startup uses
`WithDependencyAutoStart(...)` and provider dependency-start defaults, not
`WithAutoStart(...)`.

UI actions are downstream presentation choices. A UI button or menu item may
use a resource action and capability, but the UI element is not the domain
action. A UI action is custom shell behavior attached to a resource in the UI;
it may invoke a resource action, navigate to an extension view, open a wizard,
or perform another presentation workflow. Resource actions are the resource
model operations that can be guarded by access permissions. Standard lifecycle
resource actions may be displayed automatically by Resource Manager. Custom UI
actions must be registered by the UI resource provider or extension that owns
the presentation.

Resource model validation belongs at the model and resource-management
boundaries, not in UI components. A known resource type and its projected
`ResourceClass` must stay consistent across resource type contributions,
creation requests, programmatic declarations, and provider projections. When a
provider or declaration projects a known resource type with the wrong class,
Resource Manager should normalize the projected resource back to the type's
class and expose a diagnostic instead of returning an invalid resource model.

Prefer result objects or diagnostics for expected validation outcomes in domain
APIs. Exceptions are still appropriate for programmer errors and for boundary
adapters that must translate an invalid command into a stable API error, but
the reusable model rule should be expressible without throwing.

## State and capability rules

State-specific behavior belongs in the Control Plane service boundary, not in
individual UI components.

Not every resource exposes lifecycle state. Logical model resources, such as
DNS zones and name mappings, can omit `State` because they do not represent a
running service or process. `null` state means no lifecycle status is produced;
`Unknown` means the resource participates in lifecycle status but the provider
cannot currently determine the value.

The current lifecycle policy for resources that expose lifecycle state is:

- `Start`: executable for stopped, paused, or unknown resources.
- `Stop`: executable for running, starting, paused, or degraded resources.
- `Pause`: executable for running or degraded resources.
- `Restart`: executable for running, starting, or degraded resources.

Providers may expose action sets based on state, but the Control Plane should
still validate execution against the domain policy before dispatching to the
provider. A standard lifecycle action on a resource without lifecycle state is
not executable until the provider projects lifecycle state.

When an action is unavailable, return a capability reason suitable for display
or diagnostics. Do not force consumers to infer disabled states from missing
actions alone.

## API and client design

The HTTP API is a versioned contract for the Control Plane, not the product
model itself. Prefer domain-shaped abstractions for consumers, and map those
abstractions to HTTP/OpenAPI inside adapter packages.

Use OpenAPI to document and generate clients for transport details. Keep
consumer-facing code on the domain managers.

Avoid compatibility fields unless they are deliberately part of an upgrade
plan. Once a hypermedia or domain shape is chosen for a new API surface, prefer
one canonical representation.

Boundary validation should happen before internal service calls. Invalid API
payloads should return stable ProblemDetails responses rather than leaking
runtime exception details.

## Ownership

Platform-owned state:

- Resource registrations.
- Resource groups.
- Resource-to-group assignments.
- Resource dependencies declared through registration.

Provider-owned state:

- Provider resource configuration.
- Runtime state, process metadata, container state, logs, and provider-specific
  template payloads.

Templates preserve that split. CloudShell owns the group-level envelope and
orchestration. Providers own per-resource template schemas and validation.
Template import should return diagnostics for expected invalid states, including
invalid group-level envelope data, before creating platform state.

## Testing expectations

Cover behavior at the same layer where it is owned.

- Internal Control Plane state and validation behavior belongs in Control Plane
  service tests.
- HTTP shape, hypermedia affordances, authentication behavior, and remote
  client mapping belong in client/API contract tests.
- Sample viability belongs in sample smoke tests.
- Extension DSL and public resource declarations belong in abstraction tests.

For MVP stabilization, every model change should include at least one test that
guards the intended behavior and one test that guards an important invalid or
edge state.

## Structured JSON editors

Use `CloudShell.Components.JsonCodeEditor` for editing JSON and for read-only
JSON inspection. It uses locally served BlazorMonaco assets, loads on demand,
and follows the shell theme. Set `ReadOnly` for inspection. Supply `InitialValue`
and a stable resource/device key; call `GetValueAsync` when saving so the latest
keystroke is included. Refreshes must not replace an in-progress draft. For
read-only values, include the source version in the component key to refresh
without affecting a neighboring editor.

Monaco provides syntax diagnostics, but domain validation and authorization
remain mandatory at the operation boundary. External JSON schema fetching is
disabled. Editors do not reveal masked secret/certificate values. A text-area
fallback remains available if editor assets fail to load.

Resource inventory uses a compact identity column with name above lifecycle state
and friendly type name in its expanded view. Parent/child guides describe resource
hierarchy; grouping by resource group remains a separate choice. Endpoint links
use Fluent Hypertext appearance for HTTP/HTTPS addresses, with copy actions for
all displayed protocols. Lifecycle commands retain their capability checks and
show confirmation within the active list or pane.

The resource sidebar provides separate controls for widening the inventory and
hiding the sidebar; hide/show is rightmost. Widening retains the in-memory filter
and grouping. The sidebar’s **All resources** link switches to system scope.
The expanded inventory has a **Dashboard** link in its header. System dashboard
lifecycle counts open the expanded inventory with the corresponding state filter.
**No lifecycle** matches resources without a reported state and **Unknown**
matches an explicit unknown state. A fresh count link clears other filters so
the results match the count. Returning to the same state with browser Back keeps
in-memory refinements. Only the lifecycle scope is included in the URL.

Use `OperationsNavigation.ResourceGraph(resourceId)` for a dashboard link to
the graph. System scope opens the overview. A resource link carries only the
encoded `resourceId` query parameter and centers that exact visible resource.
If it disappears, the graph shows no match until it returns or the user edits
the search. Editing or resetting removes the resource scope from the URL.

The resource graph and environment map restore free-text searches and center the same
match on browser Back or Forward. They resolve the node ID against current
results and fall back to the first match if the original node has disappeared.
The last 20 searches on distinct history entries stay in page memory. Free-text
queries stay out of URLs and browser history state. Reset clears the current
entry, and opening a fresh overview starts with an empty search.

The resource graph and environment map use one keyboard tab stop for their
nodes. Arrow keys move through the nodes in map order, and Home and End reach
the first and last nodes. A tap, click, Enter or Space toggles a compact
selection panel with the full name and type. Tab reaches the detail link
when the node has a destination. Escape closes the panel and returns focus
to the node. Dragging still moves the node, and double-click still opens
available details directly.

Attention icons remain
separate from lifecycle dots and visible alongside resource names. Active failures
come from a bounded recent-event query (at most 1,000 events); later successful
lifecycle events clear resolved failures, and successful creation retries clear
earlier creation failures. Health warnings use existing summaries
and never treat a normally stopped resource as a failure by itself.

Resource inventory lifecycle progress uses the same state indicator in expanded and compact lists. Starting/stopping states and locally executing lifecycle actions stay visible on hover. Only the executing action is suppressed; other actions remain governed by Control Plane capabilities, including provider-supported stop/abort operations during startup.

Resource action confirmations use a modal Fluent dialog without navigation, shared by the list, dashboard commands, and embedded Configuration. The saved user preference **Start dependencies automatically** (Settings → Resource Management → General) defaults to enabled: Start requests dependency-first execution immediately unless the provider explicitly requires confirmation. Turning the preference off asks before each start, with a one-time dependency-first choice for resources with declared dependencies. This is a confirmation preference, not an authorization boundary; Control Plane permissions and dependency validation still apply. Confirming and cancelling preserve the current list, filters, and selection. Cancellation is an expected outcome, not a generic operation failure; provider capabilities still determine whether startup can be aborted.

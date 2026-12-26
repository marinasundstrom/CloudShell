# Extension Authoring

An extension is a Razor class library or .NET class library that references
`CloudShell.Abstractions`. UI extensions also reference Fluent UI Blazor.

## Activation authority

Host policy still decides which extensions are user-managed. In a combined
host, toggling resource types, resource providers, log providers or log
source contributors requires both `shell.configure` and
`control-plane.configure`. This includes extensions that supply a consumed
capability anywhere in their dependency chain, even if another provider
also supplies it. UI-only activation needs `shell.configure`. A standalone
WebUI registry does not control remote provider activation.

## Building consistent resource views without custom styling

Reference `CloudShell.Components` and import its namespace for standard resource
view patterns. Fluent UI Blazor remains the control toolkit: use `FluentButton`
for actions, `FluentAnchor` for navigation, and Fluent inputs, dialogs, grids,
and layout primitives for interaction. CloudShell components supply the recurring
resource presentation patterns on top. Authors should not need CSS, theme
branches, or knowledge of shell selectors for standard views.

Use the Fluent input component’s `Label` parameter for visible field labels.
A plain HTML `label for` targeting a Fluent web-component host does not reliably
name its internal input. Check the rendered accessible name, including fields
revealed by conditional options, and retain `Required` for mandatory values.

| Need | Starting point |
| --- | --- |
| Operational panel with heading and commands | `ResourcePanel` with `Title`, optional `Description`, `Actions`, and `ChildContent` |
| Independently loaded resource data | `ResourceDataPanel<TData>` for read-only snapshots, or `ResourceLoadingIndicator` for a custom loading flow |
| Responsive resource-view navigation | `ResourceViewNavigation` with `ResourceViewLink` items; one row of links when space permits and a compact view picker on phones or in narrow panes |
| Counts that open a filtered inventory | `SummaryMetricLink` inside `SummaryMetricGrid Inline="true" Compact="true"` |
| Glanceable widget counters | `SummaryMetricGrid Inline="true"` with `SummaryMetricCard Compact="true"` |
| Long diagnostic messages in widgets | `ResourceMessagePreview` with display-safe plain `Text` and localized `FullMessageLabel` and `CloseLabel`. The shell provides the Fluent dialog service. The preview limits layout space and does not redact sensitive values. |
| Match navigation | `MatchNavigation` shows an accessible position and previous/next commands. Supply `Count`, a zero-based `Index` (−1 for a selection outside the matches), and an `OnMove` callback accepting −1 or 1. The caller owns selection and wraparound. Optional child content describes the match. Localize `PositionFormat`, `EmptyLabel`, `PreviousLabel` and `NextLabel`. |
| Search matches | `HighlightedText` marks the first case-insensitive match of `Search` in plain `Text`, preserving case and encoding markup. `ResourceMessagePreview` also accepts `Search` for its preview and full message. |
| More detailed metrics in a tab | Default `SummaryMetricGrid` with compact metric cards and optional descriptions |
| Provider monitoring readings | `MonitoringMetrics Snapshot="snapshot"` for a populated `ResourceMonitoringSnapshot`. Pass an optional `Localize` function for built-in labels. Provider display names take precedence. Source details exposes metric IDs and descriptions on demand. |
| Graph navigation | `GraphControls` with zoom-in, zoom-out, and reset callbacks |
| Read-only property labels and values | `ResourceDetails` with semantic `dt`/`dd` pairs; long values wrap within the panel; narrow containers stack each label above its value |
| Secondary metadata | `ResourceDetailsDisclosure` with a localized `Title` and the same `dt`/`dd` pairs as `ResourceDetails`. A native disclosure starts collapsed and supports keyboard and touch input. |
| Linked resources with optional status | `ResourceLinkList` with `Items`, `AriaLabel`, `GetLabel` and `GetHref` |
| Read-only names and values | `ResourceAttributeList` with `Title`, `Items` and a descriptive `SearchLabel` |
| Searchable, paged list or cards | `ResourceInventory<TItem>` with `Items`, `SearchText`, an optional `FilterValue` and a page template |
| Searchable, paged table | `ResourceInventoryTable<TItem>` with `Items`, `SearchText`, `FilterValue`, `Columns` and `Cells` |
| Resource inventory inside a panel | `ResourceTable` and `ResourceTableIdentity`; keep links and commands as Fluent controls |
| No data or unavailable data | `EmptyState` with a specific title and explanation; do not substitute zero for missing values |
| Short operational forms | `InlineFormRow` with `Fields` and `Actions` fragments. Wrap each labeled Fluent input in a div. The row stacks the fields and actions when its container is narrow. |
| Editing workflow | `FormPanel`, `FormActions`, Fluent inputs, and the shared unsaved-change guard |
| Resource state and endpoint | `ResourceStateIndicator` and `EndpointLink` |

For example, an operations pane can render a populated summary without defining
classes or styles (values and refresh behavior are supplied by the provider):

```razor
@using CloudShell.Components
@using Microsoft.FluentUI.AspNetCore.Components

<ResourcePanel Title="Queue status" Description="Latest collected readings">
    <Actions>
        <FluentButton OnClick="RefreshAsync">Refresh</FluentButton>
    </Actions>
    <ChildContent>
        <SummaryMetricGrid AriaLabel="Queue counters">
            <SummaryMetricCard Compact="true" Title="Ready" Value="@Ready" />
            <SummaryMetricCard Compact="true" Title="Consumers" Value="@Consumers" />
        </SummaryMetricGrid>
    </ChildContent>
</ResourcePanel>
```

When a view is already hosted inside a shell panel (such as Configuration), use
`ResourcePanel Embedded="true"` for its internal sections. This keeps the same
heading, description, and action layout without nesting another background,
border, shadow, or padding. Standalone operational panes use the default surface.

Use `ResourceDataPanel` for independently refreshed, read-only sections such
as volume status and consumers. The loader receives a resource ID and a
cancellation token. Call the authorized domain manager and return a reference
type snapshot, or null when the resource is unavailable. Return an empty
collection for an available resource with no items.

```razor
@using CloudShell.Abstractions.ResourceManager
@using CloudShell.Abstractions.ControlPlane
@using CloudShell.Components
@inject IResourceManager Resources

<ResourceDataPanel TData="Resource" Title="Identity" ResourceId="@ResourceId"
                   LoadAsync="Resources.GetResourceAsync" Context="resource">
    <ResourceDetails>
        <dt>Name</dt>
        <dd>@resource.EffectiveDisplayName</dd>
    </ResourceDetails>
</ResourceDataPanel>

@code {
    [Parameter] public string? ResourceId { get; set; }
}
```

The panel loads on parameter updates and coalesces overlapping reads for the
same ID. It cancels pending reads on disposal or a change of ID and ignores
late completions. A failed read offers Retry without displaying exception
details. Previously loaded data stays visible on a same-resource failure.
Use a component key for any additional context that must invalidate the snapshot,
such as a different Control Plane connection. Keep rendering errors under the
shell's error boundary and handle authorization for commands separately.

Use `ResourceLinkList` for a short set of related resources. Supply visible
resources in display order, with a unique ID per row. The list wraps long
names and shows lifecycle state when available. `GetSummary` can add a
resource type, `GetIconName` selects a provider icon, and `GetProgressLabel`
can describe an action in progress. Use `GetStateLabel` to localize the
observed state. An active progress label takes precedence. The optional
`Details` fragment receives the row resource and can add related actions
below the name and state. Keep links to diagnostics in this fragment so
they are separate from the dashboard link. If a visible resource references a
dependency the user cannot open, pass its already visible label through
`UnavailableLabels`. These entries follow the links as plain text, without
an icon or lifecycle state. Include them in the page and filter counts.
For a dashboard preview, pass a limited selection and link to the full pane.
For a longer list, render it inside
`ResourceInventory<Resource>` as in Configuration → Overview.

Use `ResourceTagList` for full tag collections, optionally passing `OnEdit`
and `OnRemove` to receive the original tag key. It adds search and paging above
eight tags by default. Keep the complete dictionary as the source for edits.
For a short preview, use `ResourceTagPills` with a positive `MaxTags`.
When a parent supplies the width, set `FitWidth="true"` for a single row of
read-only pills. At 15rem or narrower it shows one pill and counts the rest.
Editable lists keep their normal wrapping behavior.

Use `ResourceAttributeList` for a dictionary of displayable strings. It sorts
keys alphabetically and adds search across names and values above six entries.
Use `ValueTemplate` for a per-value action such as copying a system label.
Set `PageSize` to adjust the threshold, or `Embedded` to place the list in an
existing detail pane. Use `@key` on the list or its parent to reset search and
paging when the user selects another record. Omit sensitive data before passing
the dictionary to the component. Search and paging operate on all supplied values.

For a dashboard count that opens matching rows, give `SummaryMetricLink`
the visible `Title` and `Value`, the filtered pane's `Href` and an `AriaLabel`
that includes the collection, category and count. Keep totals or zero counts
as plain `SummaryMetricCard Compact="true"` readings. The inline compact
grid aligns the readings in equal columns and wraps them as space permits.
Provide a separate link to the complete inventory.

Use `ResourceInventory<TItem>` for collections already loaded by the view.
Omit `FilterValue` when text search alone is sufficient.
Set `SearchPlaceholder` for a short visible prompt when the full accessible
`SearchLabel` would be clipped in a narrow toolbar.
The child template receives the current page of matching items. For example,
`ResourceDiagnosticList` groups messages on that page by severity and title
so that search and page counts still apply to individual messages.

For tabular data, `ResourceInventoryTable<TItem>` uses the same controls.
Both components accept a single category per item via `FilterValue` or
overlapping categories via `FilterValues`. For example, a running replica
with a failed repair appears under both Running and Affected slots.
Use `InitialFilter` to open a category from a dashboard link. It applies
once per component instance so a refresh keeps the user's selection.
Key the component by resource and requested category when those can change
during navigation. Reserve `all` for the unfiltered view.
Use `ResourceTableCell` in the `Cells` fragment and supply the matching column
headings in `Columns`. The table shows filters when the collection exceeds
`PageSize` (five by default) and keeps active filters available as data changes.
The category selector appears when there is more than one choice or a
category is already selected. Search remains available with a single choice.
Use distinct search, filter and pager labels when a pane contains multiple
tables. Key the enclosing view by resource ID to reset state on navigation.
See `GeneratedResourceEndpoints` for two independent embedded inventories.

For tables where users need to read one record at a time on phones, use
`ResourceTable StackOnNarrow="true"` with an `AriaLabel`. Supply a normal
`thead` with `th scope="col"` headers and use `ResourceTableCell` for each
body cell. Set each cell's `Label` to the same localized string as its header.
At 64rem of available table width or less, each row becomes a group of
labeled fields. Its first field spans the row, so put the record identity first.
At 24rem or less, the first label sits above its value to give long names
and links the full available width.
The original headers remain available to assistive technology and the visible
field labels are excluded from screen reader output. Values and controls render
once across both layouts. See the Environment page for examples.

Use `ResourceHistory` for a bounded list of events or revisions. Supply ordered
`Items`, a `Severity` selector and child content with a short title, timestamp
and readable status. Use `ResourceDetailsDisclosure` for longer metadata.
The component pages five items at a time by default. Give entries a stable,
unique `ItemKey` when they have expandable content. Key the history itself
by resource ID to reset pagination when the selection changes. Supply
localized `PreviousLabel` and `NextLabel` for each history.

Use `ResourcePager` for custom lists. Supply the zero-based `Start` offset,
`PageSize`, total item `Count` and localized `PreviousLabel` and `NextLabel`.
Show the pager when the list spans multiple pages. `OnMove` passes a page
direction (-1 or +1). The owner slices the data, clamps the offset on refresh
and resets it when the selection or sort order changes.

For optional detail tables, use `ResourceTableDisclosure` with a localized
`Title`, `PreviousLabel` and `NextLabel`. Pass the current list as `Items`,
put column headers in `Columns` and render one item's `ResourceTableCell`
elements in `Cells`. The component supplies the row, keyboard controls and
scroll region. Only the expanded page renders cells. The default `PageSize`
is 20. Paging uses the supplied list without fetching additional data.
Use Blazor's `@key` on the component to reset paging when its context changes.
See the Usage workspace for the full pattern.

Use `ResourceTableIdentity` for linked resource names in inventories. It allows
long FluentAnchor text to wrap within its column; dense tables keep their local
scroll region rather than stretching the page on small screens. The shared table
wrapper is keyboard-focusable with a visible focus outline, so arrow keys can
reveal off-screen columns. Supply `AriaLabel` to name both the table and its
scroll region.

`ResourcePanel` owns light/dark surfaces, padding, heading spacing, wrapping action
layout, and the standard tab width limit. Adjacent panels receive consistent
spacing. Set `IsRefreshing` while updating retained content to show a Fluent
progress strip without inserting content or shifting the layout; the panel also
exposes its busy state and a named status for assistive technology. Use it at the tab's top level; a dashboard widget is already framed by
the shell and should contain the summary directly. Inline metric grids wrap and
avoid extra surfaces inside widgets. RabbitMQ and SQL Server widgets and container
application monitoring demonstrate these patterns.

Application configuration, environment, storage, device enrollment profiles, and
container deployment panes keep load failures local, offer retry,
and retain their last successful snapshots during a failed refresh. Deployment
also preserves the same-resource form draft. Editing is disabled until current
deployment information is available again. A response for an older resource selection cannot replace the
current pane.

Device inventory refreshes replace the resource and device list together after a
successful load. The selected detail component stays mounted while loading or
showing a refresh error, preserving its desired-state editor. A successful response
that no longer contains the selected device returns to the list. Identity-reference
lookups in device details fail locally with a retry action, retaining the device
and editor as well as a previously resolved identity label. Stale identity results
are discarded after selection changes.

Endpoint exposure actions load tunnel availability and same-group load balancers
independently. A lookup failure exposes a scoped retry without hiding DNS actions
or inventing a fallback load-balancer route. Resource navigation invalidates old
lookup results before they can supply action targets for the new selection.

Density is selected in Quick settings and saved as a user preference.
Compact favors desktop scanning; Comfortable increases spacing and command/input
hit areas for touch use. The main navigation uses the same saved density. The setting changes presentation without hiding data.
`ResourcePanel`, `ResourceTable`, `ResourceDetails`, and `SummaryMetricCard` inherit
the workspace density automatically. Custom layouts can use
`--cloudshell-panel-padding`, `--cloudshell-table-row-padding`,
`--cloudshell-detail-row-gap`, and `--cloudshell-summary-padding` with their own
fallbacks. Do not hard-code compact spacing over these inherited tokens.

These are optional, composable UI contracts, not a second control framework or
new resource/API model. Providers still own data retrieval, authorization-aware
commands, cancellation, loading/error handling, and refresh behavior. UI-only
composition adds no persistence or API/client fields and must not expose secrets.
The CloudShell host loads the shared component stylesheet and theme tokens;
extensions only need their own stylesheet for genuinely specialized visuals.
Custom charts remain a supported escape hatch. Verify populated, empty, unavailable,
long-label, keyboard, narrow-screen, and both-theme states. See
[operations workspace](operations-workspace.md) for contribution registration,
layout ownership, widget icons, and the distinction between dashboards and tabs.

Settings, resource Configuration, and other `CloudShellTabbedLayout` consumers
share a bounded content panel beside their navigation. The default content cap is
`--cloudshell-tab-content-width` (72rem). Use `FullWidth="true"` on the layout or
its `CloudShellCoreShellSectionTabbedLayout` wrapper for a deliberate wide data
workspace. Standard forms and detail pages should retain the default.

At 56.25rem of available layout width or less, a grouped selector replaces the
section list. For route-backed sections, request navigation in
`SelectedItemChanged` and derive `SelectedItemId` from the confirmed route.
Updating the selected item before navigation completes can dispose a form
while the user is still deciding whether to discard edits. The CoreShell
section wrapper handles this for Settings contributions.

Resource views contributed to the operations workspace receive responsive navigation
automatically. Set `OperationsWorkspaceIds.Icon` on a custom pane to use the same
icon in the row and menu. The shell measures localized links as the available
width changes. Providers need no additional scripts or mobile menus. When
using `ResourceViewNavigation` in another host, supply localized titles and label,
derive `IsCurrent` from the actual route, and serve the standard
`CloudShell.Components` static assets. The picker uses a Fluent button and
Fluent links in a browser popover. It needs no menu provider. Links wrap
when the script or browser popover support is unavailable. Supply an optional
`Shortcut` link for direct access beside the picker. The operations workspace
uses Dashboard. Both layouts use the same icons, routes and navigation guards.
Cancelling an unsaved-change prompt keeps the current selection.

CloudShell has separate extension surfaces for the shell UI and for
Control Plane or Resource Manager behavior. They are logically related for
most user-facing resource providers, but they target different apps. The
CloudShell UI and the Control Plane may be hosted together in one ASP.NET Core
process during development, or they may run as separate deployable services.

Resource Manager is itself a CloudShell integration. It is built-in and
central to the current product, but it should be treated as a peer of other
CloudShell extensions at the shell boundary rather than as the shell itself.
Resource Manager has a shell extension that plugs into CloudShell UI. The
backend for that shell extension is the Control Plane service. Resource
Manager then exposes its own extension model for resource providers,
resource-specific UI, resource actions, templates, and provider-backed
operational data.

Use the precise terms when the boundary matters. "Resource Manager shell
extension" means the CloudShell UI integration. "Resource Manager backend" or
"Control Plane side" means the backend services. "Resource Manager" by itself
may describe the whole product area or capability package that includes both
halves.

A CloudShell capability package is the product/package boundary that usually
groups those pieces. For example, a Docker capability package can include a
Control Plane provider, resource type definitions, declaration helpers, logs,
and Resource Manager UI. An identity capability package can be cross-cutting
and contribute provider behavior, permissions, diagnostics, shell views, and
SDK helpers. The extension is the in-process registration mechanism; the
capability package is the installable environment capability. The intended
distribution model is NuGet: a capability package can ship one or more
assemblies that expose `ICloudShellExtension` implementations, host
registration methods, UI components, provider services, and client helpers.

See [shell customization design goals](shell-customization.md),
[current UI composition](ui-composition.md), and the
[shell composition future direction](future/shell-composition.md) for the
broader product objectives behind these extension points.

## Specification Docs

| Area | Use |
| --- | --- |
| [UI extension architecture](extensions/ui.md) | Base shell UI extension model: shell views, sidebar navigation, shell-hosted views, cross-extension navigation, and start page customization. Future shell composition extends this into menu groups, child items, settings pages, notifications, and named content areas. |
| [UI composition](ui-composition.md) | Current experimental composition libraries and standalone Blazor sample: typed IDs, registry, menu/link/title/section components, normal Blazor routing, and current limitations. |
| [Resource Manager UI extensions](extensions/resource-manager-ui.md) | Resource-specific UI built on the base UI extension architecture: Add Resource forms, update components, generated details, tabs, detail routes, and resource UI actions. |
| [Control Plane resource providers](extensions/control-plane-resource-providers.md) | Non-UI resource-provider extensions: resource projection, creation, procedures, logs, templates, programmatic declarations, and provider examples. |
| [Resource model providers](resource-model-providers.md) | ResourceDefinition-based provider contracts: type providers, capability and operation providers, graph validators, apply providers, projection providers, and provider parity expectations. |
| [Resource provider integration workflow](extensions/control-plane-resource-manager.md) | How user-facing resource providers pair Control Plane behavior with Resource Manager UI integration. |

## Boundary

Control Plane resource provider registration is not the same thing as
CloudShell UI registration.

The base UI extension architecture is the shell-level Blazor contribution
model. Resource Manager UI extensions build on that model for resource-specific
presentation. Control Plane resource-provider extensions are non-UI services
that project and operate resources.

This creates two extension layers. A CloudShell extension can contribute a
top-level product area such as Resource Manager, observability, or an
extension-owned workspace. Resource Manager, as one of those product areas,
can also accept resource-provider contributions through Resource Manager
contracts that span UI and Control Plane behavior.
In this model, a resource provider is not extending the CloudShell shell
directly when it contributes a resource type or resource detail view. It is
extending Resource Manager, and Resource Manager projects the appropriate UI
side into CloudShell UI while using the Control Plane as its backend.

A Control Plane provider contributes resource behavior: projection, creation,
procedure execution, logs, templates, provider-owned runtime state, and
provider-owned configuration. Resource Manager UI contributions contribute
resource presentation: Add Resource forms, update components, tabs, detail
routes, and UI actions. Generic shell UI contributions contribute navigation,
custom views, and shell-hosted workspaces.

Most user-facing providers should ship both surfaces together. A provider that
only registers Control Plane behavior is programmatic-only unless another UI
extension contributes the Resource Manager experience. That may be intentional,
but it should be a product decision rather than an accidental omission.

When implementing any resource provider or other Control Plane extension,
consider the matching CloudShell UI integration. It is not technically required
for hosts that do not use CloudShell UI, but if the feature is intended for
interactive users, the Resource Manager UI integration is part of the expected
product surface.

For split hosting, register the capability package's Control Plane side in the
Control Plane application and the package's UI side in the CloudShell UI host.
UI integrations should consume their product area's public managers and client
adapters. For Resource Manager UI, that means Resource Manager/Control Plane
abstractions such as `IControlPlane` or `IResourceManager`, which can be backed
by an in-process implementation in a combined host or a remote adapter in a
split host. The core CloudShell UI shell should only know that Resource
Manager contributed shell surfaces; it should not own Control Plane behavior
or resource-management backend state.

UI extensions do not have to use the same component stack everywhere. They can
render extension-owned pages or tools with their own presenters when they own
that surface. Shell-owned areas are different: menus, pages, sections,
settings, notifications, and other CMS-like shell surfaces should be integrated
through CloudShell extension services and public contracts. A concrete shell
implementation then renders those contributions with its chosen presenters.
This lets an extension call a layout, notification, or composition service as a
normal integration point without depending on `CloudShell.Hosting` internals or
the Fluent UI presenters used by the built-in shell.

## Entry Point

Implement extension entry points for the surfaces the package supports. A
package can expose both a Control Plane extension and a CloudShell UI
extension, but their registrations should stay separate:

```csharp
public sealed class AcmeControlPlaneExtension : ICloudShellExtension
{
    public CloudShellExtensionManifest Manifest => new(
        Id: "acme.infrastructure",
        DisplayName: "Acme Infrastructure",
        Description: "Tools for Acme's on-premise environment.",
        Version: "1.0.0",
        Provides: ["acme.resources"],
        Consumes: ["resource-manager.resources"]);

    public void Configure(ICloudShellExtensionBuilder builder)
    {
        builder
            .AddResourceProvider<AcmeResourceProvider>()
            .AddLogProvider<AcmeLogProvider>()
            .AddScoped<IAcmeClient, AcmeClient>();
    }
}

public sealed class AcmeUiExtension : ICloudShellExtension
{
    public CloudShellExtensionManifest Manifest => new(
        Id: "acme.infrastructure.ui",
        DisplayName: "Acme Infrastructure UI",
        Description: "CloudShell UI integration for Acme infrastructure.",
        Version: "1.0.0",
        Provides: ["acme.resources.ui"],
        Consumes: ["resource-manager.resources"]);

    public void Configure(ICloudShellExtensionBuilder builder)
    {
        builder.AddCompositionModule(
            CompositionModuleId.Create("acme.infrastructure"),
            composition =>
            {
                composition.AddPage(
                    PageId.Create("acme-dashboard"),
                    "Acme Dashboard",
                    "/acme-dashboard");
            });

        builder
            .AddResourceType<Pages.RegisterAcmeCluster>(
                id: "acme.cluster",
                displayName: "Acme Cluster",
                description: "Register an Acme cluster as a CloudShell resource.",
                icon: "server",
                order: 50)
            .RegisterView<Pages.AcmeDashboard>()
            .AddNavigationItem<Pages.AcmeDashboard>(
                text: "Acme Dashboard",
                icon: "grid",
                order: 51);
    }
}
```

Use `builder.AddCompositionModule(...)` for new shell pages, menu items,
settings sections, or other composition-backed UI contributions. The older
navigation APIs remain for compatibility while existing extensions migrate to
composition-native menu and page registrations.

Expose a package-level registration method:

```csharp
public static class AcmeCloudShellExtensions
{
    public static IControlPlaneBuilder AddAcmeBackend(
        this IControlPlaneBuilder builder) =>
        builder.AddExtension<AcmeControlPlaneExtension>();

    public static ICloudShellBuilder AddAcmeUi(
        this ICloudShellBuilder builder) =>
        builder.AddExtension<AcmeUiExtension>();
}
```

The host installs the extension through DI:

```csharp
builder.AddCloudShellControlPlaneApplication(
    configureBuiltInResourceModelProviders: null,
    configureControlPlane: controlPlane =>
    {
        controlPlane.AddAcmeBackend();
    });

builder.AddCloudShellUi(ui =>
{
    ui.AddAcmeUi();
});
```

In the intended NuGet distribution flow, the host references the package and
calls its registration method in the appropriate host application. Split
hosting may require referencing the package in both the Control Plane
application and the CloudShell UI host, or referencing separate provider/UI
packages when the capability is split across assemblies.

## Activation

`AddExtension<T>()` registers the extension as supported and enabled by host
configuration. Use this for programmatic development environments where the
host code defines the active environment.

Shared environments can register an extension as supported but leave activation
to the Extensions UI and the persisted activation store:

```csharp
builder.AddCloudShellUi(ui =>
{
    ui.AddSupportedExtension<AcmeExtension>();
});
```

Supported extensions are disabled until the UI enables them. Host
configuration can also force an extension off:

```csharp
builder.AddCloudShellUi(ui =>
{
    ui.DisableExtension<AcmeExtension>();
});
```

Host-enabled and host-disabled extensions cannot be changed from the UI. UI
activation state is persisted by `ICloudShellExtensionActivationStore`; the EF
Core persistence provider stores it in the `ExtensionActivations` table.

## Validation

CloudShell validates extension registrations at startup:

- extension IDs must be unique
- view routes must be unique
- shell-hosted view IDs must be unique
- shell-hosted view menu item IDs must be unique within each hosted view
- at most one extension can configure the shell start route
- the shell start route must point at a route contributed by an installed
  extension
- consumed capabilities must be provided by an installed extension

Invalid extension sets fail during startup with a concrete error.

## Trust Model

The current model loads extensions in-process. Extensions can register services
and execute arbitrary .NET code, so only trusted extensions should be
installed.

Untrusted or independently deployed integrations should eventually use an
out-of-process provider protocol over HTTP or gRPC while retaining the same
resource contracts at the host boundary.

## Resource registration gallery and wizards

`ResourceTypeContribution` remains the UI registration contract. Its
`ResourceClass` places the type in the Add Resource gallery; display name,
description, and ID are searchable. An explicit `?type=` link opens that type's
registration component directly, preserving contextual query values and local
return URLs. Unknown types display a recovery link instead of selecting an
unrelated type. The gallery does not infer creation support from lifecycle
capabilities: providers that use templates or launchers retain their authoring
instructions in their registration component.

The built-in provider UI currently uses authoring-entry pages, not creation
wizards, for executable applications, SQL Server, RabbitMQ, container apps,
and the types registered with `Shared.Pages.RegisterResource`. These pages consistently identify the
selected type and link to Resource Templates. They have no form fields or
draft navigation to validate. Provider-owned wizard coverage for these types
remains a separate implementation gap; the platform wizard checks do not cover
provider creation. The five packaged application types (.NET, JavaScript, Java,
Go, and Python) instead share `ApplicationArtifactResourceEditor`: creation uses
Basics, Application package, and Review wizard steps. Names, groups (including
deferred new groups), layout, package kind, and entry path use the non-secret
draft model. File handles are kept only in the active component through Back/Next;
leaving the wizard or reloading requires selecting the file again. Missing host
upload support, layouts, package kind, entry path, or package blocks progression.
Configuration Store and Secrets Vault use provider-owned Basics, Service endpoint,
and Review steps. Name and an explicit HTTP(S) endpoint are required. Optional group
creation is deferred until submission. Creation applies a CreateOnly template through
`IResourceTemplateManager` and leaves the resource stopped. Values, secrets, and
certificates are managed in operations panes after creation. Secrets and certificate
contents must never be included in the reusable browser draft cache.

UI packages can reference `CloudShell.Components` and compose
`ResourceRegistrationWizard<TDraft>` with any number of
`ResourceRegistrationWizardStep` entries. Each entry supplies a title, a
`RenderFragment`, and an optional synchronous validation function returning a
user-facing error or null. The wrapper uses Fluent UI's wizard, keeps step
content mounted, validates forward navigation, and offers Back, Next, and Create
resource. Providers own the field model, step order, validation, review content,
and creation callback. The seven built-in platform registration forms use this
same component; no provider-specific wizard registry is required.

```razor
<ResourceRegistrationWizard TDraft="DraftModel" @ref="Wizard"
    Steps="Steps" @bind-Draft="Draft" OnCreate="CreateAsync" Error="Error" />

@code {
    private ResourceRegistrationWizard<DraftModel> Wizard = default!;
    private DraftModel Draft { get; set; } = new();
    private string? Error;
    private IReadOnlyList<ResourceRegistrationWizardStep> Steps =>
    [
        new("Basics", Basics, () => string.IsNullOrWhiteSpace(Draft.Name)
            ? "Name is required." : null),
        new("Provider options", Options),
        new("Review", Review)
    ];
    // Basics, Options, and Review are provider-owned RenderFragments bound to Draft.
    // CreateAsync validates provider options and calls IResourceManager.CreateResourceAsync.
    // After success, await Wizard.CompleteAsync() before navigating to the result.
    public sealed class DraftModel
    {
        public string Name { get; set; } = "";
        public string Region { get; set; } = "";
    }
}
```

Built-in runtime creation flows are owned by `CloudShell.ControlPlane.Providers.UI`.
`RegisterProviderResource` composes Basics, Runtime, and Review steps for container
apps, Docker containers, SQL Server, SQL databases, RabbitMQ, Docker hosts, and container
hosts. Its typed `ProviderCreationDraft` creates existing `ResourceDefinition`
attributes and typed dependency references, then applies them through
`IResourceTemplateManager` with `CreateOnly`. Runtime selection is revalidated
against the current inventory at submission. SQL databases depend on a selected
SQL Server; their provider-managed server attribute is never authored directly,
and physical database creation remains a separate operation. New hosts do not
silently replace the default host. RabbitMQ uses provider-generated credentials.
SQL Server requires an explicit edition; its administrator credentials remain
host configuration. No workload is started by these forms.

`RegisterInfrastructureResource` provides declaration flows for executable
applications, Identity Provisioning, Host Configuration Source, Virtual Network,
Local/macOS Host Networking, and Local Volume. `InfrastructureCreationDraft`
retains only non-secret path/reference choices, deferred groups, and selected
network mapper IDs. Its single template builder is used for preview and apply.
Executable command arguments and secret environment inputs are intentionally not
cached by these forms; advanced configuration stays with templates and providers.
Identity provider IDs refer to operator-configured providers rather than creating
new credentials or identity-provider registrations. Virtual networks can remain
logical-only, or depend on any resource advertising `networking.endpointMapper`, which is
revalidated before submission. Host networking starts with unknown readiness;
provider-managed host configuration counts are not authored. Local Volume uses
the host provisioner's allocation contract; the separate Volume wizard handles
volumes backed by an existing storage resource.

These declaration flows use `IResourceManager` and `IResourceTemplateManager`,
including remote Control Planes. They do not inspect WebUI-local files, assume the
WebUI operating system is the host OS, invoke setup/provision/start operations, or
claim that an optional host adapter is installed. Runtime availability remains
owned by provider operation projections and diagnostics. The wizard explains the
required executable controller, identity setup handler, configuration inspector,
network reconciler, or volume provisioner before creation. Both YAML and JSON
previews preserve the provider definition and typed dependencies.

Event Broker and Device Registry reuse the provider-owned service-endpoint flow
alongside Configuration Store and Secrets Vault. Endpoints must be explicit HTTP
or HTTPS addresses without credentials, query strings, or fragments. The common
shell does not infer a creation flow for arbitrary resource types: custom
providers still own their steps, validation, and definition projection.

CloudShell targets both development and production hosting, including on-premise
environments. These forms serve both uses. Registration is
not a production-readiness guarantee: storage, network exposure, authentication,
and provider/runtime readiness still need appropriate environment configuration.
Advanced deployment configuration remains available through resource definitions
and templates. Drafts are client-tab conveniences, not persisted deployments.

Template-backed wizards supply `TemplatePreview` to the shared wizard: a
side-effect-free callback receiving `yaml` or `json` and serializing the same
template builder used by submission. Review displays this in a collapsed Fluent
accordion above the navigation buttons, with a read-only Monaco viewer. Providers
must keep secrets out of previews. `TemplatePreviewNotice` explains any values
only available at submission, such as a deferred group's generated ID or an
uploaded package revision. Previewing never creates groups or uploads packages.
Command-backed platform forms do not claim to generate a resource template.

Draft caching is explicitly opt-in through the supplied typed model. **Never put
passwords, credentials, secret values, or entire resource/runtime objects in
that model.** Keep sensitive inputs in separate component fields. Drafts are
serialized into a bounded in-memory map in the current browser document, keyed
by model type and registration URL, including contextual query parameters.
They are saved after rendering and before internal navigation. Returning to the
same wizard restores its non-secret model and step; Start over restores initial
values. `CompleteAsync` clears the draft after successful creation. At most
20 abandoned drafts are retained. Reloading or closing the page discards this
cache; no localStorage, sessionStorage, server persistence, or API draft entity
is introduced. Blazor Interactive Server still owns the active rendered
component; the resumable draft cache lives in the browser.

This is a WebUI authoring affordance. Resource definitions, provider validation,
permissions, dependency orchestration, and persistence remain behind existing
Control Plane/domain manager contracts. Remote clients and language SDKs keep
using the same creation APIs and do not acquire wizard concepts. Creation errors
remain in the wizard until step navigation or another submission; step validation
errors describe the current step rather than lingering from earlier steps. Review
views should name effective defaults explicitly and show inherited settings as
read-only (for example, a storage-owned volume inherits its group and provider).
Critical selections such as a DNS zone or a custom provider ID must be validated
before leaving their configuration step. As before, duplicate submission is disabled, and cached values must
be validated again against current providers and permissions. The wizard never
serializes arbitrary provider objects or shows raw exception text to users.

The resource type owns its entire initialization flow. The shell neither inserts
mandatory steps nor takes over provider creation logic. Identity fields,
`ResourceRegistrationGroupSelect`, review fragments, and the wizard itself are
optional building blocks; custom types can replace any of them or use a wholly
custom registration component. Provider-defined steps may execute their own
validation and initialization logic before invoking domain operations.

The optional group helper keeps a `ResourceRegistrationGroupDraft` in the typed
wizard model. An Add group button beside the selector opens a dialog for its
name and description. Use group selects the pending entry marked “(new)”; Cancel
leaves the prior selection unchanged. Pending groups can be edited before
submission. Default group requires no creation. A proposed name/description
causes no writes during editing, step navigation, or cancellation. After provider
validation, the final creation callback calls `ResolveAsync` with the domain
manager's group-creation method, then passes the returned ID to resource
creation. Group-create authorization remains enforced by the Control Plane.
Owned child resources, such as volumes attached to Storage and name mappings
inside a DNS Zone, continue to inherit their owner's group.

Group and resource creation currently use two existing domain operations, not a
distributed transaction. If resource creation subsequently fails, the newly
created group remains selected and can be reused on retry without duplication.
The UI must not report success until the resource operation succeeds. An atomic
combined group/resource domain operation is not introduced by this UI helper.

Registration flows may default safe common choices, but must require critical
identity, destination, and routing values. Context from an explicitly selected
resource may prefill related fields; arbitrary inventory order must not choose
a destination. Validate required values at their step and again on submission.

### Reusable code editor

`CloudShell.Components.CodeEditor` hosts Monaco with `Language` (`yaml` or
`json`), `Label`, `InitialValue`, and `ReadOnly` parameters. Read current content
with `GetValueAsync()` before applying. `InitialValue` is a creation-time value;
use `SetDocumentAsync(value, language)` to replace content without remounting Monaco.
`JsonCodeEditor` remains a JSON-specific wrapper for existing provider views.
Both editors expose `ValueChanged` for user edits, including the text fallback.
Owners use this callback to track drafts with `UnsavedChangesState`, clear the
baseline only after a successful save, and guard local navigation that does not
change the URL. Device desired-state editing demonstrates this pattern; its
navigation summary identifies the changed field without exposing JSON values.
The shared loader uses bundled assets and follows the shell theme. A plain text
fallback remains available if browser assets fail to load. Resource Templates
uses this component for import editing and read-only export previews; server-side
template diagnostics remain authoritative (YAML highlighting is not schema validation).

### Independent panel loading

In `CloudShell.Hosting.Components.Layout`, set `PageHeading.CompactOnMobile` for
views where the title and commands are sufficient on phones. Keep essential
instructions in the panel because the compact heading hides its eyebrow and
description on small screens.

Use `DeferredPanelContent` inside an interactive view for each independently
loaded section. Supply localized `LoadingLabel` and `FailureLabel` strings and a
`LoadAsync(CancellationToken)` callback. The component starts after interactive
render, skips overlapping refreshes, cancels on disposal and offers local retry.
Use `@ref` to call `RefreshAsync()` from a page command. The component keeps
successful content mounted during refresh and shows a stale-data notice if
refresh fails. The callback owns its data, so publish related results together
only after successful reads and a cancellation check. Key the component by
resource or environment when scope can change. Keep authorization checks in
the owning view and use the domain managers for data access. Use `ShellPanel`
for a render error boundary around each independently rendered panel.

For a widget that already provides its own layout, use one
`CloudShell.Components.PanelRefresh` per independent read. Call
`TryLoadAsync` on the Blazor renderer context. Polls while a read is pending
are skipped. Check the supplied token after the last await and before publishing
results. Handle provider errors locally and retain the previous snapshot on a
failed refresh. Use `IsLoading` for the first spinner and `aria-busy` on
populated content. On a selection change or loss of access, call `Cancel()`
and clear the previous data before loading again. Dispose the helper with the
component. See `SignalsWidget` and `RabbitMQOverviewWidget` for examples.

### Graph controls

`CloudShell.Hosting.Components.Layout.GraphControls` supplies the common Fluent
zoom-in, zoom-out, and Reset view buttons, accessible labels, and themed toolbar.
Place it inside a positioned graph container. Bind `ZoomIn`, `ZoomOut`, and
`Reset` for Blazor-owned interactions; `Disabled` disables the set together.
Existing JavaScript graph renderers can use `SelectorPrefix` to bind the
`{prefix}-zoom-in`, `{prefix}-zoom-out`, and `{prefix}-reset` hooks instead.
Use a distinct prefix for each JavaScript-owned graph. The component owns the
control presentation, while the graph owner defines fitting, zoom limits, and
panning behavior. It does not impose a graph layout or data model.

`GraphNodeCard` renders an SVG node using the same card surface as the resource
graph. Supply center coordinates `X`/`Y`, `Label`, optional `Subtitle`,
`StatusLabel`/`StatusKind`, and an `Icon` fragment (for example `ResourceKindIcon`).
The card is 200 by 64 SVG units; layout owners must reserve that space and end
connections at its boundary. Long labels are shortened visually while the full
label and status remain available in the SVG title and accessible label. The
component renders presentation only; wrap it in a navigation link or provide
interaction in the owning graph.

`CloudShell.Hosting.Components.ResourceManager.ResourceRelationshipDiagram` is
available for compact, static resource neighborhoods. Supply authorized `Resources`,
`GetLabel`, and an optional `SelectedResourceId`. In Razor, bind a string expression
explicitly (for example `SelectedResourceId="@Context.ResourceId"`). It uses shared
resource icons, state indicators, node styling, and resource dashboard links.
Dependency, parent, and owner edges retain distinct line styles. Connections route
between columns. Below 540 CSS pixels of diagram space, the component switches
to a stacked list automatically. Incoming links to the selected resource appear
as dependents, child resources or owned resources. Other links keep their
original direction. Both layouts use the same visible resources. The region has a bounded
height and supports keyboard scrolling; use the full resource graph for larger
interactive exploration. The component renders supplied relationships and does
not fetch resources or infer observed traffic. The built-in Relationships widget
shows up to 24 resources, keeps the selected resource first, and displays the
visible/total count when the preview is truncated. Neighborhood membership matches
resource IDs case-insensitively and only includes resources in the supplied,
authorized inventory.

### Optional resource creation support

A resource-type UI contribution may set `requiresResourceDefinitionSupport: true`
on `AddResourceType`. The Add resource gallery then requires a matching resource
type ID in the connected Control Plane's definition schema catalog, read through
`IResourceTemplateManager`. Direct links use the same availability check, and a
catalog failure offers retry. Contributions without this flag keep their existing
behavior, including legacy registration workflows outside the Resource model.

This controls creation affordances, not authorization or existing resource views.
It does not register a provider in the Control Plane. Development Tunnel uses this
flag because its runtime is explicitly enabled by the host; see
[Development tunnels](resources/development-tunnels.md).

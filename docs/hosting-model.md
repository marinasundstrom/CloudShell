# Hosting Model

CloudShell hosting describes how the conceptual application surfaces from
[CloudShell architecture](architecture.md) are assembled into concrete ASP.NET
Core host applications. The architecture document owns the definitions of
CloudShell UI, Control Plane, CloudShell environment, capability package, and
extension surface. This document focuses on the supported host shapes and
registration patterns. The current implementation is .NET-based, and the
CloudShell core can remain C#/.NET-based, but CloudShell should not be framed
as a .NET-only platform. The platform direction is that the host
bootstrapping and resource-graph authoring experience is ecosystem-neutral:
other languages should be able to define the graph, configure startup, launch
or control the C# host process, and operate CloudShell through supported
launchers, SDKs, generated clients, and the Control Plane API.

CloudShell is intended to be the same platform in both roles. In local
development it can run as a combined host that gives developers a resource
manager, lifecycle control, diagnostics, observability, identity, storage,
networking, and endpoint/name mapping while they are still declaring resources
in code. In on-premise hosting it can run as a standing environment with
durable Control Plane state, installed providers, shared runtime placement,
and operator-facing Resource Manager workflows. The local development shape is
therefore not a separate dashboard product; it is the hosting platform running
close to the developer.

This mirrors the practical separation between a host application and the
capabilities it loads: the host chooses deployment shape and configuration;
capability packages contribute resource behavior, UI support, services, and
client helpers.

For destination-owned files, see [tenant and environment storage](resource-storage.md).
Review its migration guidance before enabling tenant or environment settings
on an existing installation. The same host can provision [Blob Storage](resources/blob-storage.md#managed-provisioning)
from resource declarations.

## Local tenant and environment creation

An administrator can deliver [creation events](resource-storage.md#creation-events)
before the first Control Plane startup. Run the combined host from its deployment
directory with the same trusted configuration, [lifecycle registry](resource-storage.md#shared-coordination)
and service identity as the server. Configure script paths in host settings. Each command
accepts one flag and exits without opening a listener.

```sh
export CloudShell__EnvironmentAccess__TenantId=example
dotnet CloudShell.Host.dll --create-tenant

export CloudShell__EnvironmentAccess__EnvironmentId=test
dotnet CloudShell.Host.dll --create-environment
```

Tenant creation needs only the configured tenant ID and tenant creation
script. Environment creation requires an explicit environment ID and at
least one applicable lifecycle script. It also registers the tenant if needed.
For a tenantless assignment set `CloudShell__EnvironmentId` and omit the
environment access section. Repeated commands share the startup registry.
Exit code 0 means registration is complete, 1 signals failure and 2 signals
extra arguments. No recurring preparation runs during these commands.
Registration grants no access. Server startup still validates membership,
authentication and the files mount.

Custom Control Plane hosts can invoke `CloudShellLifecycle.CreateTenant(builder)`
or `CloudShellLifecycle.CreateEnvironment(builder)` from
`CloudShell.ControlPlane.Hosting` in a trusted administrative process.
These methods use the supplied host builder configuration. Keep them out
of request handlers and resource actions.

## Architectural Direction

The current hosting shapes below describe implemented .NET composition and
local launch behavior. The target architecture distinguishes three concepts:

- a **Control Plane distribution**, which may contain only the Control Plane
  or combine it with the CloudShell UI
- a **Control Plane instance**, which is a running realization of that
  distribution
- a **Control Plane endpoint**, which is the URL and Web API contract used by
  the CLI, Launchers, UI, SDKs, and automation

`CloudShell.LocalDevelopmentHost` is the standard development-oriented
combined distribution. Custom host applications can produce Control
Plane-only or combined distributions with different capabilities and defaults.

The CLI receives a `ResourceTemplate`; a programmatic Launcher produces one.
Both follow the same conceptual flow: launch or locate a compatible
distribution, wait for the Control Plane endpoint, and apply the template
through the Web API. Once the endpoint and credentials are known, the client
does not need to know whether the distribution is an executable, service,
container, remote deployment, or combined UI process. A client that performed
the launch may retain a lifetime handle so it can stop or monitor that
application-scoped instance.

A Control Plane instance can therefore be lifetime-bound to a CLI or Launcher,
run as a separate externally managed service, or run as a resident service
supervised by a future CloudShell daemon. The daemon is the preferred durable
system-service boundary for hosting-platform scenarios. Current recorded
process state and daemon-style CLI commands are implementation precursors, not
the completed daemon architecture. See
[Control Plane execution model](future/control-plane-execution-model.md).

CloudShell supports three registration shapes:

- UI only: host the CloudShell shell and custom UI extensions.
- Control Plane only: host resource providers, stores, declarations, and APIs.
- Combined: host both in one ASP.NET Core process.

The explicit UI and Control Plane registrations are useful for split
deployments. Combined hosts compose those same registrations in one process.
Clustered Control Plane deployments, multi-Control Plane UI/federation, and
cross-language host bootstrapping are future hosting shapes; current host
registration should avoid assumptions that would make those shapes impossible.

Shell-level integrations that project Control Plane activity into UI state,
such as notifications and toasts, must support both combined and split
deployment shapes. A combined host can subscribe to Control Plane facts
in-process and register the Control Plane notification projection, store,
producer API, and UI query adapter in the same container. A split UI host must
use remote adapters for Control Plane notification queries, producer calls, and
change signals so the shell UI does not depend on in-process Control Plane
services or local notification storage. SignalR should be the preferred split
host notification change signal: the Control Plane owns the hub and emits
lightweight invalidation events, while the UI re-queries notification state
through the Control Plane notification API. Polling or cursor recovery can
remain available for reconnect and missed-signal handling.

The reusable shell UI and hosting helpers live in `CloudShell.Hosting`, a Razor
class library that references ASP.NET Core. Web SDK projects reference
`CloudShell.Hosting` and keep their own `Program.cs`, appsettings, environment,
and scenario-specific extension registrations.

The combined-host convenience methods live in `CloudShell.AppHost`. That
package references both `CloudShell.ControlPlane` and `CloudShell.Hosting`, so
UI-only hosts do not pull in Control Plane hosting by accident.

## UI-Only Host

Use the UI-only host when an application wants CloudShell navigation, layout,
localization, authentication plumbing, and extension-provided views without
hosting Control Plane stores or APIs.

```csharp
using CloudShell.Hosting;
using CloudShell.Hosting.Components;

var builder = WebApplication.CreateBuilder(args);

builder
    .AddCloudShellUi(ui =>
    {
        ui.AddExtension<SampleWorkspaceExtension>();
    });

var app = builder.Build();

await app.UseCloudShellUiAsync();
app.MapCloudShellUi<App>();

app.Run();
```

In this shape, extension views can contribute routes and navigation through the
same extension model as a full host. Resource Manager and Control Plane
endpoints are not registered unless the host adds them separately.

UI-only hosts can install UI-only capability packages or the UI side of a
broader capability package. The package's Control Plane providers and
declarations must run in the Control Plane service when the UI needs resource data or
operations.

UI-only hosts persist CloudShell environment preferences, such as theme and
collapsed navigation, independently through the local
`ICloudShellUserSettingsProvider`. The default `Shell:EnvironmentSettings:Storage`
value is `Local`, which stores settings in `Data/environment-settings.json` under the UI
host content root. Settings are scoped to the authenticated user when one is
available; when authentication is not enabled, the provider uses a local
profile.

See `samples/CloudShell.UiExtensionHost`.

## YAML App Host And Host Profile

The first installed local-development MVP uses `cloudshell run` with a
project-local `cloudshell.yaml`. The CLI package carries the published
`CloudShell.LocalDevelopmentHost` payload at the exact same version, starts it
in the foreground with the YAML directory as its content root, applies the
template after readiness, and owns the process tree until Ctrl+C. An adjacent
`appsettings.json` configures the host profile, while `.cloudshell` beside the
template is the default data root.
Without adjacent host settings, the loopback-only MVP defaults authentication
off. Authentication is an explicit project host-setting choice for this path.

This shape requires neither a repository checkout nor a launcher project and
does not use daemon state. Provider validation, lifecycle operations, logs,
telemetry, persistence, and Resource Manager projection remain inside the
launched host. See `samples/YamlAppHost`.

The bundled CLI host is compiled with container-backed Configuration Store,
Secrets Vault, and Device Registry as its default because their service source
projects are not part of the installed tool. Running
`CloudShell.LocalDevelopmentHost` directly from this repository defaults those
same resource types to process-backed services. Both modes consume the same
resource definitions and provider configuration; see
[Built-in service runtime](built-in-service-runtime.md).

## Launcher App And Host Profile

The future launcher authoring shape preserves the same separation between the
application declaration and the CloudShell host process:

- A launcher app defines the distributed application with Resource Model
  builders, emits a `ResourceTemplate`, and either launches a CloudShell host
  profile or applies the graph to an existing Control Plane.
- A host profile composes the Control Plane, CloudShell UI, provider packages,
  and runtime adapters. It does not need to contain the application graph.

This keeps C# aligned with TypeScript/JavaScript and future language
integrations. The C# launcher is the go-to builder when the application does
not need to customize CloudShell itself. Launcher apps should target
`CloudShell.LocalDevelopmentHost` by default. That project is the stable
local-development CloudShell host profile with the built-in Control Plane, UI,
Resource Manager, provider presets, and local runtime adapters. Custom host
profiles remain appropriate when a scenario needs additional CloudShell host
extensions or host-specific services. `CloudShell.AppHost.Launcher` only knows
how to author and apply templates; the app project references whichever
provider builder packages it needs, but the launcher package does not reference
`CloudShell.ControlPlane`, `CloudShell.Hosting`, or provider runtime services:

A launcher can run any CloudShell host profile, and that host profile can be
configured with a narrow or broad resource/provider set. The default local
development host is intentionally configured with the widest built-in support
that is useful during development: host-run application resource types,
trusted local path ResourceDefinition apply, local runtime adapters, and local
identity defaults. A hosted or team-owned profile should normally be narrower,
with container apps as the default application deployment mode and host-run
application resource types enabled only when the host operator deliberately
supports that workflow.

```csharp
using CloudShell.AppHost.Launcher;
using CloudShell.ControlPlane.Providers;

var app = CloudShellDistributedApplication.CreateBuilder("sample", args);

app.DefineResources(resources =>
{
    var settings = resources
        .AddConfigurationStore("settings")
        .WithEndpoint("http://localhost:5101");

    resources
        .AddJavaScriptApp("frontend", "../App")
        .WithReference(settings)
        .WithHttpEndpoint(host: "localhost", port: 5175, targetPort: 5175);
});

return (await app.RunAsync(new()
{
    CliProjectPath = "../../CloudShell.Cli/CloudShell.Cli.csproj",
    HostProjectPath = "../../CloudShell.LocalDevelopmentHost/CloudShell.LocalDevelopmentHost.csproj",
    HostUrl = new Uri("http://127.0.0.1:5099"),
    ControlPlaneUrl = new Uri("http://127.0.0.1:5099")
})).ExitCode;
```

`CloudShell.LocalDevelopmentHost` is ordinary CloudShell hosting code with the
built-in local development presets installed. It composes Resource Manager UI,
built-in resource model providers, local runtime adapters, and the built-in
resource identity provider as the default local identity provider:

```csharp
var builder = CloudShellApplication.CreateBuilder(args);

var cloudShell = builder.AddCloudShellControlPlaneApplication(
    configureBuiltInResourceModelProviders: null);

builder.AddCloudShellUi(ui =>
{
    ui.AddExtension<ResourceManagerExtension>();
    ui.AddBuiltInProviderResourceManagerUi();
});

var app = builder.Build();

await app.UseCloudShellControlPlaneAsync();
await app.UseCloudShellUiAsync();
app.MapCloudShellControlPlane();
app.MapCloudShellUi<App>();

app.Run();
```

Launcher-owned `appsettings.json` files are forwarded to this host through
`--host-settings`. They can configure host behavior such as persistence,
provider runtime settings, and local development identity users under
`ResourceIdentity:BuiltIn:Users`. Custom host profiles can still choose their
own provider set, authentication mode, persistence, identity provider, and UI
extensions by composing the same hosting APIs directly.

## Application Resource Host Settings

Hosted CloudShell profiles should prefer container apps for application
workloads. Host-run application resource types are available for local
development and explicit artifact-backed hosting scenarios, but they are
opt-in for a hosted profile:

```json
{
  "ApplicationResources": {
    "HostRunResourceTypesEnabled": false
  }
}
```

`ApplicationResources:HostRunResourceTypesEnabled` controls the built-in
providers and Resource Manager UI entries for executable, .NET, JavaScript,
Java, Go, and Python host-run app resources. It does not disable
`application.container-app`.

Application artifact uploads are gated separately:

```json
{
  "DeploymentArtifacts": {
    "Enabled": true,
    "Store": {
      "Kind": "FileSystem",
      "RootPath": "Data/deployment-artifacts"
    }
  }
}
```

`DeploymentArtifacts:Enabled` must be true before the Control Plane accepts
application artifact layout, upload, validation, revision, apply, or restore
operations. A store must also be configured for uploads. The physical store
location is host configuration, not user-authored resource state.

The local Docker container-app runtime publishes a single-replica HTTP app
directly on its declared host endpoint. Apps with multiple replicas instead
receive per-replica probe ports and a local ingress on the declared endpoint.
Every replica joins the shared CloudShell Docker network with both its unique
replica alias and the logical resource name, so dependent container apps can
use the resource name for service discovery regardless of replica count.

Local path ResourceDefinition apply remains a third, separate host setting:
`ResourceManager:AllowLocalPathResourceDefinitions`. Hosted defaults keep it
disabled. `CloudShell.LocalDevelopmentHost` enables it, along with
`ApplicationResources:HostRunResourceTypesEnabled`, because launcher-authored
local development graphs commonly contain `project.path`, `executablePath`,
script paths, build contexts, and working directories that are meaningful only
on a trusted local host.

The launcher/profile split supports both local bootstrap and attach/update
flows. A launcher can start the configured local host profile through the CLI,
or it can target a running local, split, team-owned, or on-premise Control
Plane by URL and credentials. In both modes the Control Plane owns provider
validation, lifecycle, logs, telemetry, persistence, and Resource Manager
projection. Samples that need custom CloudShell host wiring can still keep a
host profile next to the launcher, but the launcher remains separate and does
not reach into host services.

See `samples/CSharpAppHost`.

## Combined Host

For local development, the UI and Control Plane can run in the same ASP.NET Core
process. This remains supported, and it is still useful for simple hosts,
compatibility, and host-profile implementation. It should not be treated as the
only C# launcher authoring model.

```csharp
using CloudShell.Hosting;
using CloudShell.Hosting.Components;
using CloudShell.Hosting.ResourceManager;
using CloudShell.Hosting.Shell;

var builder = WebApplication.CreateBuilder(args);

builder.AddCloudShellControlPlaneApplication(
    configureBuiltInResourceModelProviders: null,
    configureControlPlane: controlPlane =>
    {
        controlPlane.DefineResources(resources =>
        {
            resources
                .AddConfigurationStore("example")
                .WithDisplayName("Example Configuration")
                .WithEndpoint("http://localhost:5138");
        });
    });

builder.AddCloudShellUi(ui =>
{
    ui
        .AddExtension<ResourceManagerExtension>()
        .AddExtension<TelemetryExtension>()
        .AddExtension<UsageExtension>();
});

var app = builder.Build();

await app.UseCloudShellControlPlaneAsync();
await app.UseCloudShellUiAsync();
app.MapCloudShellControlPlane();
app.MapCloudShellUi<App>();

app.Run();
```

The combined-host shape starts with
`AddCloudShellControlPlaneApplication(...)`. That method installs the Control
Plane plus the built-in Resource Model provider defaults for the
resource-management experience. The UI remains explicit: call
`AddCloudShellUi(...)` separately and register shell extensions, Resource
Manager extensions, and provider-owned Resource Manager UI integrations in the
UI callback.

The request pipeline is explicit as well. `UseCloudShellControlPlaneAsync()`
and `MapCloudShellControlPlane()` install backend middleware and API endpoints.
`UseCloudShellUiAsync()` and `MapCloudShellUi<TRootComponent>()` install the
shell middleware and UI routes. A combined local-development process calls
both sets; split hosts call only the side they run.

In this mode, the Resource Manager UI integration consumes the same
Control Plane-facing abstractions as a split host, but the registered
implementation is in-process and backed by Control Plane services. The
CloudShell UI shell still hosts Resource Manager as an integration rather than
owning Control Plane behavior directly.

When resources are still declared programmatically in a combined host, the same
host process starts the local Control Plane, installs the providers, maps the
UI, and gives provider implementations the local process context they need to
start executable, project, or container-backed resources. The local Control
Plane remains the owner of resource registration, lifecycle policy, dependency
startup, provider dispatch, logs, and API projection. New C# samples should
prefer the launcher/profile split unless they are specifically proving
combined-host behavior.

Combined hosts can install both sides of a capability package in one process.
For example, an application-resource package can register Control Plane
providers and programmatic declaration helpers, while the same package
contributes Resource Manager UI components for adding, updating, and inspecting
those resources.

Shell environment preferences still go through
`ICloudShellUserSettingsProvider`. Combined hosts can keep the default local
storage backend or set `Shell:EnvironmentSettings:Storage` to `ControlPlane` to store
them through the in-process Control Plane settings endpoint. These settings are
not part of the Control Plane resource model or `IControlPlane` domain facade.

Authentication is shared inside the ASP.NET Core process. The shell and Control
Plane use the same configured authentication scheme, cookie/session state, and
`ClaimsPrincipal`, so no OAuth token forwarding is required between the shell
and Control Plane services.

The default host models each configuration service instance as an individual
`configuration.store` resource. The configuration provider owns the local
runtime process and exposes resource logs directly, while still keeping store
definitions and Resource Manager integration under the configuration resource.

For container-backed local development, `UseLocalDevelopmentDefaults()`
registers Docker as the default container host and keeps lifecycle execution
on CloudShell's built-in default orchestrator unless the user has already saved
a different Resource Manager orchestration selection. Use `AddDockerProvider()`
plus `resources.AddDocker()` when the Docker host should be authored in the
resource template and manage discovered child containers. A default configured
docker-compatible container host can still be projected as an implicit
resource in the realized runtime model and selected by resources when policy
allows it.

See `samples/CloudShell.ResourceHost`.

## Control-Plane-Only Host

Use the Control Plane-only registration when APIs, resource providers, and
persisted state should run separately from the UI.

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddCloudShellControlPlaneApplication(
    configureBuiltInResourceModelProviders: null,
    configureControlPlane: controlPlane =>
    {
        controlPlane.DefineResources(resources =>
        {
            resources
                .AddConfigurationStore("shared")
                .WithDisplayName("Shared Configuration")
                .WithEndpoint("http://localhost:5138");
        });
    });

var app = builder.Build();

await app.UseCloudShellControlPlaneAsync();
app.MapCloudShellControlPlane();

app.Run();
```

The Control Plane owns:

- Resource providers.
- Resource declarations.
- Provider-owned resource configuration.
- Resource registrations, groups, and dependencies.
- Resource procedures and logs.
- The versioned Control Plane API.
- User-scoped CloudShell environment settings for UI hosts that select
  `ControlPlane` settings storage.

Control Plane-only hosts install the Control Plane side of capability packages:
providers, stores, declarations, provider-owned services, templates, logs,
actions, and API-backed behavior. They do not need to install Resource Manager
UI integrations unless the same process also hosts the CloudShell UI.

## Future Control Plane Scale-Out

Shared on-premise environments should eventually be able to scale the Control
Plane beyond one process. The intended direction is:

- Control Plane API replicas can run behind a load balancer and serve
  domain-shaped API requests.
- One primary controller owns singleton work such as lifecycle reconciliation,
  scheduled polling, resource-state convergence, and lease-sensitive provider
  actions.
- The primary controller is selected through a durable lease, leader election,
  or equivalent store-backed mechanism so another process can take over after
  failure.
- Background subsystems can run as independent workers when they do not need
  to live in the request-serving API process.

Candidate worker subsystems include log-source readers, log persistence,
telemetry ingestion, health polling, notification fan-out, and provider
reconciliation. For example, a log worker may be assigned a bounded set of log
sources, read from providers or runtime hosts, and persist normalized entries
to the configured log store. API replicas and UI hosts then query the Control
Plane log APIs instead of each process opening its own readers against the
same sources.

This scale-out model must keep Resource Manager coherent. Users should still
see one resource graph, one activity history, one authorization boundary, and
one set of provider-owned diagnostics even when the deployment is split across
API replicas, a primary controller, and workers. Worker processes must honor
the same resource/provider boundaries as in-process services and should use
leases, work assignments, or subscriptions to prevent duplicate polling,
duplicate log ingestion, and conflicting provider actions.

Future agents extend this shape for host-local execution and observation. An
agent is an execution participant in the same environment authority: it can
receive typed assignments, run provider-side operations near the runtime host,
renew leases, and report observed state. Agents do not own the resource graph
or global placement decisions; the Control Plane remains responsible for
desired state, identity, policy, operation history, and reconciliation.

The local-development and simple on-premise shapes can continue to run these
roles in one combined process. New Control Plane subsystems should still avoid
assuming that every API host owns every stateful background loop.

## Split Host

For shared on-premise environments, the UI and Control Plane can be hosted
separately.

The UI host owns:

- Blazor shell rendering.
- Navigation and layout.
- Shell integrations such as Resource Manager UI, which may register client
  adapters backed by the remote Control Plane API.
- Authentication challenge UX when required by the deployment.
- A Control Plane credential used by Resource Manager or other integration
  adapters that need to call the remote backend.

```csharp
builder.Services.AddRemoteControlPlane(options =>
{
    options.BaseAddress = new Uri("https://control-plane.example.com");
});
```

Declarative resources must be configured in the Control Plane application:

```csharp
var controlPlane = builder.AddCloudShellControlPlane(controlPlane =>
{
    controlPlane.DefineResources(resources =>
    {
        resources
            .AddConfigurationStore("shared")
            .WithDisplayName("Shared Configuration")
            .WithEndpoint("http://localhost:5138");
    });
});

controlPlane
    .AddConfigurationProvider()
    .AddSecretsProvider();
```

The UI host should not declare resources. Resource Manager UI should discover
resources through its configured Control Plane adapter so one shared Control
Plane remains the authority for checked-in configuration, persisted state,
provider actions, and authorization.
Install cross-cutting capability packages on both sides when they include both
resource behavior and UI support: the Control Plane application receives the
provider/runtime registrations, and the UI host receives the shell or Resource
Manager integrations that talk to the remote Control Plane.
The remote settings adapter is separate from `IControlPlane`. Set
`Shell:EnvironmentSettings:Storage` to `ControlPlane` when the split UI should persist
CloudShell environment settings with the Control Plane instead of in the UI
process. When authentication is disabled on the Control Plane, settings fall
back to the Control Plane's local profile.

### Split-hosting authentication

Implemented today, split hosting configures the UI host with a remote Control
Plane base URL and registers the remote `IControlPlane` adapter. The adapter
can run without credentials, use a static bearer token, or acquire a
client-credentials token from the built-in Control Plane token authority.
Authored services running as CloudShell resources can also use the SDK-style
resource credential flow by passing `DefaultCloudShellResourceCredential` to
the remote Control Plane client. See [SDK clients](sdk-clients.md) for package
boundaries and usage:

```csharp
builder.Services.AddRemoteControlPlane(
    new Uri("https://control-plane.example.com"),
    new DefaultCloudShellResourceCredential(),
    ["ControlPlane.Access"]);
```

Authentication can still be configured through the existing ASP.NET Core
authentication modes, and the Control Plane API is protected when
authentication is enabled.

The direction is that split-hosting authentication remains primarily a
configuration concern:

- Configure the UI host for user sign-in with the shared OIDC authority.
- Configure the UI host with a Control Plane credential that can authenticate
  to the Control Plane protected API resource on behalf of the signed-in user.
- Configure the remote `IControlPlane` adapter to use that credential and attach
  the required authentication metadata to HTTP calls.
- Configure the Control Plane instance to validate credentials from the same
  authority or trusted authentication abstraction.

For OAuth-based deployments, the remote call should carry the token in the
standard authorization header:

```text
Authorization: Bearer <control-plane-access-token>
```

For server-rendered Blazor or a BFF-style UI host, the browser keeps only the
UI host's session cookie. The UI server's configured Control Plane credential
acquires the authentication material and the remote adapter forwards it to the
Control Plane. Browser JavaScript should only hold provider credentials when
the deployment intentionally uses a public client architecture.

The credential abstraction should be similar to Azure SDK credentials: the host
configures a credential, the remote adapter requests authentication material
for the target protected API resource, and transport code attaches the
resulting headers or other metadata. Shell views and extensions continue to call
`IControlPlane` without knowing how the deployment authenticated.

For Azure-style OAuth providers, model each separately hosted CloudShell
service as its own API resource. The Control Plane might use an identifier such
as `api://cloudshell-control-plane`; delegated scopes and app-only permissions
are defined on that resource, and the Control Plane validates that incoming
tokens were issued for it. Other providers can use equivalent service
identities, API keys, certificates, signed requests, or mesh identities.

Apply that model only to resources that expose an independently protected API.
Many CloudShell resources are managed through the Control Plane and do not need
their own provider-specific authentication registration. When a resource
provider does expose a protected runtime API, its setup needs both CloudShell
resource registration and protected API authentication metadata so clients can
authenticate to that runtime API.

The runtime service still owns enforcement. If the protected API is implemented
by a process or container started by CloudShell, that process or container must
validate credentials on its own HTTP endpoints. CloudShell can pass endpoint,
credential, and dependency metadata to the service, but it is not an automatic
reverse proxy or policy enforcement point for every resource API.

Protected API metadata for resource-owned runtime APIs is directional. The
current remote adapter credential support covers Control Plane calls only.

## Resource Manager Read-Only Mode

Hosts can disable Resource Manager write affordances in the UI by setting:

```json
{
  "ResourceManager": {
    "ReadOnly": true
  }
}
```

The same setting can be supplied through environment variables as
`ResourceManager__ReadOnly=true`.

Read-only mode is a UI policy for inspection-focused environments, especially
local-development hosts where programmatic declarations should remain
authoritative. It hides or disables Resource Manager creation, lifecycle,
update, import, identity-provisioning, image-deployment, and delete controls in
the hosted UI. It is not a Control Plane security boundary; authorization and
API enforcement still belong to the Control Plane.

## Orchestrator Dependency Behavior

Resource Manager can control what happens when a Start or Restart action tries
to auto-start dependencies and one of those dependencies cannot start. The
default is fail-fast:

```json
{
  "ResourceManager": {
    "DependencyStartFailureBehavior": "FailAction"
  }
}
```

Set `DependencyStartFailureBehavior` to `WarnAndContinue` when the orchestrator
should record dependency-start warnings but still attempt to start the
requested resource. The same setting can be changed from Resource Manager
Settings unless appsettings provides an explicit value.

## Environment connections

Local development normally uses one environment and one Control Plane. It needs
no environment catalog or switcher. Shared on-premise installations can offer
Test, Staging, Production, or other named environments, each with its own Control
Plane and data directory. Tenant membership and destination authorization remain
separate from the connection metadata.

`CloudShell.ControlPlane.Client` provides an opt-in
`AddControlPlaneEnvironmentCatalog` registration. It validates and snapshots
`ControlPlaneEnvironmentOptions`: `DefaultEnvironmentId` and `Environments`, whose
entries contain `Id`, `DisplayName`, `BaseAddress`, and `ConnectionProfile`.
The configuration section name is `CloudShell:EnvironmentConnections`; hosts may
bind that section in the registration callback. Existing hosts do not bind it
automatically.

An empty catalog preserves existing local/single-connection behavior. A single
entry becomes the default; multiple entries require an explicit registered default.
IDs are case-insensitively unique ASCII identifiers. Base addresses must be absolute
HTTP(S) URLs without embedded credentials, query, or fragment; reverse-proxy base
paths receive a trailing slash. Connection profiles are server-side references,
not tokens or passwords. Configuration is snapshotted so subsequent mutation cannot
retarget a catalog entry.

This catalog is an administrator allow-list, not a user-visible authorized list.
`TryGet` does not grant access. It does not replace existing Control Plane managers
or enable switching. Extensions must not use catalog presence as authorization or
mutate shared client options.

### Destination-bound clients

`AddControlPlaneEnvironmentConnections` registers the scoped
`ControlPlaneEnvironmentConnectionFactory`. Hosts must also register the catalog
and a scoped `IControlPlaneEnvironmentAccess`. There is no default access provider:
the host must authorize the current caller and resolve a fresh credential and
scopes for the selected destination/profile. Never share a credential's token cache
across callers or destinations. Credential providers own secure token acquisition;
the remote Control Plane still enforces every operation's permissions. Catalog
configuration by itself does not implement tenant membership.

To opt into [tenant membership](authentication-and-authorization.md#tenant-membership-and-environment-admission),
register `AddTenantEnvironmentAccess<TResolver>(membershipOptions)` alongside
the catalog and connection factory. Bind `TenantMembershipOptions` to the same
tenant roster as the destinations. A scoped host implementation of
`IEnvironmentCredentialResolver` supplies the current authenticated principal
and obtains a fresh delegated credential for that principal and destination.
Use the active circuit identity for interactive Blazor. A shared administrator
credential would erase the caller's identity at the destination.

Use `TenantEnvironmentAccess.ListAccessibleAsync` for user-visible choices.
It filters the catalog without acquiring credentials. The factory checks the
current caller again when connecting, including for the configured default.
These registrations do not enable switching or replace the host's UI managers.

`ConnectAsync(environmentId)` returns an owned `BoundControlPlaneEnvironment`.
Its `ControlPlane` implements the existing domain managers for resources, templates,
events, lifecycle, logs, traces, metrics, usage, health, and notifications. Its
`Settings`, `TagColors`, and `ContainerHostSettings` projections use the same HTTP
client and authentication binding. Scopes are snapshotted. Unknown destinations,
authorization failures, and cancellation do not fall back to another environment.

Each bundle retains its destination for its lifetime, including in-flight requests.
Callers dispose it after operations complete or are cancelled. Bundles share pooled
transport lifetime but not authentication handlers; disposing one does not dispose
another's transport. The default operational transport disables redirects and
cookies, and rejects requests outside the selected base URI before authentication.
This prevents automatic credential forwarding and cookie reuse between connections.
Host overrides of the transport must preserve these guarantees.

The client factory is opt-in. Existing default manager registrations remain
unchanged. Routed shells can also use [environment selection](#environment-selection).

### Delegated WebUI connections

Blazor hosts can use `AddDelegatedEnvironmentAccess<TProvider>` in place of
`AddTenantEnvironmentAccess<TResolver>` to bind a connection to the signed-in
user. The host supplies its normal `AuthenticationStateProvider` and an
`IDelegatedEnvironmentTokenProvider` implementation. For example, with
`DirectoryTokens` implemented by the host extension and a validated catalog
already registered, configure the UI services as follows.

```csharp
builder.Services.AddControlPlaneEnvironmentConnections()
    .AddDelegatedEnvironmentAccess<DirectoryTokens>(membershipOptions);
```

Resolve `TenantEnvironmentAccess` to list authorized destinations and
`ControlPlaneEnvironmentConnectionFactory` to connect by ID in the same scope.
Use the returned managers only for that connection and dispose the bundle
when leaving the environment.

- The client requires HTTPS and asks the token provider on each request for a
  bearer access token for the captured user and catalog destination. The host
  maps the connection profile to the target audience and required scopes.
  It owns provider-specific acquisition, refresh and any secure token cache.
  Never substitute a service identity or send the browser sign-in cookie.
- A new sign-in invalidates existing connections, including requests still
  acquiring a token. Repeated notifications for the [same verified ticket](#routed-circuit-reconnects)
  can preserve the original credentials.
  Authentication providers must notify state changes. Already dispatched
  commands may still finish. [Log streams](#delegated-log-streams) follow the login lifetime.
- An absent token or invalidated connection fails locally. No token is
  persisted by this adapter. Destination membership and permissions still
  apply independently. The host supplies the directory token provider.
  Enable [routed hosting](#environment-bound-shell-routes) to offer environment selection.

### Server-side sign-in sessions

`AddDelegatedCookieSessions(scheme)` opts one cookie scheme into an in-memory
ASP.NET Core ticket store. The browser receives a protected cookie reference.
The authenticated principal carries an opaque login handle. A circuit can
use `IDelegatedCookieSessions` to retrieve its sign-in access token and a
session-ended cancellation token after the original request has gone away.
The handle must match the authenticated issuer and subject. Multiple logins
for one person stay independent. Keep the handle and ticket server-side.

Sign-out, replacement, host shutdown and the earlier of the fixed cookie or
saved token expiry end the binding. The Keycloak adapter checks again after
token exchange. Requests already sent cannot be recalled. There is no sliding
renewal or background refresh. Sign in again after expiry. This store is for
a single UI process. A restart loses sessions. Multi-node ticket storage and
external logout propagation remain open. Other cookie schemes are unaffected.

### Environment-bound shell routes

A split host can register `AddEnvironmentRoutedControlPlane(routes)` alongside
the catalog and delegated access. Use [the Keycloak sample](../samples/SplitHosting/README.md#routed-shell)
for configuration. Each map entry associates a catalog ID with an exact
HTTPS UI origin. Keep origins stable across restarts. Bookmarks, browser
storage and open tabs rely on this mapping. The default catalog entry,
query parameters and browser storage never select a fallback.

The server supplies the request origin to the router. For each prerender
and interactive scope, `ICloudShellEnvironmentBinding` checks the location,
the current user's tenant grants and the [destination identity](control-plane-api.md#environment-identity)
before constructing routed layouts or pages. Login, setup, logout and access
denied use the account layout independently. The navigation, heading and
settings show the catalog display name. Failed admission shows a generic
denial with a full reload option. A changed sign-in or ended
delegated cookie session disposes the bundle and removes routed content.
Reload to establish a fresh binding.

Resource, deployment, notification, telemetry and other domain managers,
Control Plane user settings, tag colors and default container host settings
share the scoped bundle. Extensions should resolve these services inside
the admitted page and avoid caching managers or results across scopes.
Routed registration selects Control Plane settings storage. Custom provider clients, external
streams, CLI and launchers need their own destination and caller checks.
A previously dispatched operation can still finish on its original Control Plane.

### Environment selection

The interactive top bar offers an environment menu when at least two
destinations are admitted. Otherwise the environment label stays unchanged.
The current choice is marked. Select another environment to open its resource
inventory in the same tab. No resource ID, query or return URL follows the
switch. The origin in a bookmark identifies the destination. Other tabs and
the host default remain independent.

If the [navigation guard](#unsaved-navigation-protection) detects unsaved edits
or a [kept draft](#registration-drafts), choose Stay on this page or Discard
and switch. The switch waits for a decision and cannot proceed during a save.
A probe failure leaves edits and the original environment intact. After approval,
the shell removes the old view and unload guard, clears drafts, then loads
`/resources` on the selected origin. Sign-in may be required. If the destination
denies access on arrival, it shows its own denial page. The old binding cannot
resume. Back and Forward remain subject to normal origin admission.

The routed binding implements `ICloudShellEnvironmentSwitcher`.
`ListChoicesAsync` starts with the admitted destination and checks other
configured routes against tenant membership and the destination identity
endpoint using short-lived delegated connections. Denied, mismatched and
unreachable alternatives are omitted. Each probe has a five-second timeout.
Choices expose only the catalog ID, display name and current flag.

`SwitchAsync` accepts a configured ID. It probes again before asking the shell
to confirm departure. Failure or cancellation leaves the old binding in place.
Concurrent selections are ignored. Approval ends the binding, cancels its
provider lifetime and reports the configured `NextOrigin` through invalidation.
The destination must independently admit the new login and circuit. No new
Control Plane endpoint, stored selection or change to launcher or SDK targeting
is required.

### Routed circuit reconnects

The scoped Blazor circuit handler rechecks a retained connection on each
transport reconnect. The original, still-active server ticket must match the
current principal. `IDelegatedCookieSessions.GetSessionEnded` supplies the
unique lifetime token for that login. A second ticket for the same issuer
and subject counts as a different sign-in. Providers without this proof and
unresolved authentication notifications fail closed.

The shell rechecks membership and calls the destination identity endpoint
with the bound user's credential. Success keeps the current component tree
and managers. Failure ends the binding and clears the routed view. Reload to
start a new circuit. An expired or evicted circuit needs a fresh page load.
A browser that is offline cannot receive sign-out or other server updates
until it communicates with the host again. This check does not implement
continuous roster synchronization or credential refresh.

### Delegated log streams

A remote `ILogSession.StreamAsync` obtained from an environment bundle follows
the caller cancellation token, log session and bundle lifetime. Delegated
streams also follow the captured authentication revision and, when available,
the specific server ticket. Signing out, replacing that login or retiring the
binding cancels pending reads. If a consumer pauses between entries, the client
closes the response even before the next read. Dispose the session and enumerator
normally. Start a new session after fresh admission. Custom provider adapters
must cancel their own subscriptions on `BoundControlPlaneEnvironment.Ended`.

The destination independently [ends log sessions](observability.md#log-session-authorization)
on changes to the caller's mapped role grants. Directory logout and changes
to the startup membership snapshot have no automatic push channel to the shell. Standalone bearer clients, CLI and
launchers do not share the browser ticket lifetime.

### Routed provider views

When the UI host loads the built-in provider UI extension, container app
`Deployment` and `Scale and replicas` use the admitted scope's resource, deployment,
event, template and replica managers. [Live Keycloak coverage](authentication-and-authorization.md#live-keycloak-delegation)
checks the same app ID against independent destinations. SQL Server database
inventory reads child and visible database registrations through the scoped
resource manager. The test verifies different database names for the same
server and database IDs. The test host loads the extension explicitly. The
minimal split UI keeps its original dependencies.

Provider views resolve runtime services through `GetProviderAdapter<T>()`.
Single-destination hosts retain their ordinary service registrations. Routed
hosts accept only scoped adapters registered with
`AddRoutedProviderAdapter<T>(connection => ...)` after admission. The factory
receives the same `BoundControlPlaneEnvironment` as the page's managers.
Use those authorized managers for destination calls. Keep caches within the
adapter scope, link subscription cancellation to `connection.Ended`, discard
late results and release resources on disposal. A new circuit starts fresh.
Provider-specific endpoints still require their own delegated authorization.
Never forward a Control Plane credential to a resource endpoint.

Event Broker requires `IEventBrokerStreamReader` in routed mode and skips
direct broker HTTP and local token issuance. The Keycloak fixture supplies
a test reader that projects a destination-specific marker through the scoped
resource manager. The default split UI ships no remote runtime adapters.
Device Registry, Configuration Store, Secrets Vault and RabbitMQ show unavailable
states without their respective managers or providers, even when local services
exist. The RabbitMQ dashboard also skips polling and chart loading. Load balancer editors enumerate
only admitted certificate catalogs through `GetProviderAdapters<T>()`.
The generated environment-variable and app-setting editor requires a local
registration store and declines routed access before resolving providers.
Storage can show registered dependencies without a runtime catalog. Host orchestration
configuration is unavailable in routed settings. With no scoped adapter, the
shell uses an empty orchestration snapshot and default action and health settings.
Test custom adapters with matching resource IDs and different grants before
enabling them. No new resource, persistence, launcher or SDK contract is required.

## Unsaved navigation protection

The shell owns one `UnsavedNavigationGuard` and a circuit-scoped
`CloudShell.Components.UnsavedChangesState`. Resource panel links, configuration
subview links, ordinary routes, and browser history use the same confirmation.
Stay (also Escape) retains the current view and draft. Discard allows navigation;
it does not clear drafts before navigation actually succeeds. Reload/external
navigation uses the browser's unload confirmation.

Editors register a named disposable lease, report dirty/busy state, and dispose
it when removed. Editors can use `UpdateChanges` with display-safe field summaries.
`UnsavedFieldChange.Compare` compares saved and proposed values, omitting equal
fields; values are hidden unless the caller explicitly opts into displaying them.
The confirmation offers Stay on this page and Leave without saving. A collapsed
Review unsaved changes section lists changed fields and, for display-approved
values, saved and proposed values. Never opt secret values, credentials, or credential-bearing URLs
into display. Legacy editors can still report dirty/busy flags without details. A failed save keeps the dirty
state; a successful save clears it. Busy saves cannot be discarded through the
internal dialog. New pending work invalidates approval of an older state.
Extensions that replace panels without route navigation must call
`ConfirmNavigationAsync` with their confirmation presenter before replacing the
content, and only change selection after approval.

Current coverage includes dashboard layout edits, resource tags (including text
not yet added as a pill), resource configuration Apply forms, Configuration Store
values, Secrets Vault secrets/certificates, and container application deployment,
scaling, and routing, plus default container-host settings. Resource group and
local user creation, access assignments and Resource Manager preferences also
participate. The dialog lists only the editor name for these forms. Passwords
and permission values never enter draft snapshots or the review dialog. Deployment, scaling,
routing, and default host settings compare against their saved baseline: returning
fields to their saved values clears the warning. Inactive cookie-only fields do not
count as changes when session affinity is disabled. Other editors currently retain
their existing dirty detection; field-level summaries require explicit adoption.
Scaling refreshes retain each independently edited form;
saving replicas does not discard a routing draft (or vice versa). Deployment
refreshes preserve an intentionally empty image field. Collapsing the tag panel preserves
its draft. Configuration editor parameters do not reload a draft on parent
rerenders; changing the resource or editing context does reload it. Providers must
register their own independently saved operational forms. This is not automatic
form detection. Extensions must report changes and in-flight saves explicitly.

Configuration panels with an Apply button use `ResourceConfigurationContext`.
The shell watches input and change events. Call `MarkChanged()` for edits made
by buttons or other controls, including adding or removing settings. Return
`ResourceConfigurationContext.Rejected` for invalid input or a rejected update.
A thrown exception, error signal or edit made while Apply is running retains
the warning. Only a successful result for the submitted revision clears it.
Use display-safe validation messages. This editor state stays in the UI.

### Registration drafts

`ResourceRegistrationWizard<TDraft>` uses the shell guard. Stay preserves the
live form. Leave without saving discards it. Keep draft and leave is offered
for a single dirty wizard with a restorable model. It retains the model and
step on disposal and consumes the snapshot on return. Start over restores the
initial model. Failed creation keeps the form. Call `CompleteAsync` only after
a successful create and before navigating. While creation is busy the guard
blocks internal departure.

Supply a non-secret model and bind `DraftChanged`. Set `HasTransientInput` for
unrestorable state such as file selection. Pending tag text and transient input
block draft retention. The scoped cache holds up to twenty snapshots in server
memory, keyed by model type, relative route including resource type and query,
and `DraftId` (default `default`). Use distinct IDs for multiple drafts on one
route. The circuit supplies the login, tenant and environment boundary.
Invalidation and route gate disposal clear the cache. A new tab, reload, login
or destination starts fresh. A verified reconnect retains the same circuit.
No draft is written to browser storage, user settings or the Control Plane.
This UI-only behavior adds no template, API, launcher or SDK data.

## Persistence

Programmatic declarations are startup configuration by default. Calling
`Persist()` tells the owning provider to apply the resource through the same
setup path used by the UI. Existing persisted state is left unchanged unless the
declaration uses `Persist(overwrite: true)`.

This is the transition from code-first local development to Control
Plane-managed environment state. In the local combined-host flow, developers can
model and run a distributed app entirely from programmatic declarations. Once a
declaration is persisted, the Control Plane and provider stores become the
record for that environment, and later local changes should be treated as
updates to promote into that Control Plane state.

Deployment is a separate mechanism. `Persist()` records the resources and
provider configuration; it does not deploy them to a target host. An on-premise
CloudShell environment should be treated as a deployment target: a standalone
CloudShell cloud environment, potentially for shared hosting, similar in role
to future targets such as Azure or AWS. Deployment should use the orchestrator
deployment API once that API is available. Whether deployment is triggered from
a CLI, Resource Manager UI, or another automation surface is a later decision.
Until then, shared or on-premise environments should keep declarations in the
Control Plane that owns the environment, while UI hosts remain clients of
that Control Plane.

See [Programmatic resources](programmatic-resources.md) for the declaration API.

UI status-page re-execution excludes `/api` paths. API errors preserve their original status and response body; they are not routed through a Razor error page.

### Remote access to the local CloudShell host

The local development distribution registers an authenticated, bound loopback WebUI
endpoint as a tunnel target after startup. Resource Manager can expose it on demand.
`DevTunnels:CloudShell` host settings select startup activation, temporary/reserved
URL lifetime, and restricted/public tunnel access. The C# foreground launcher also
provides `WithCloudShellTunnel(...)`. No public exposure is enabled by default.
See [Development tunnels](resources/development-tunnels.md#tunneling-cloudshell-itself)
for custom-host registration, proxy handling, callback configuration, and limitations.

## Environment customization

Checked-in launcher and UI-host settings can configure environment presentation
and non-secret extension settings under `CloudShell:Environment`. See the
[customization guide](environment-customization.md) for C# builder examples,
color tokens, logos, custom CSS, compatibility, and current limits.

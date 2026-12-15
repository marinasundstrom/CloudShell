# Development tunnels

Development tunnels expose local HTTP(S) resource endpoints through a public
provider URL. The first implementation uses Microsoft's `devtunnel` CLI and
supports temporary sessions and attached reserved tunnels. The Control Plane owns runtime execution; launchers
only author the graph. See [Networking](../networking.md) and
[Service discovery](../service-discovery.md#explicit-observed-endpoint-selection).

## Authoring

Register runtime support in a custom Control Plane with `UseDevTunnels(...)`.
The local development distribution registers it by default. Install and log in to
`devtunnel` on the execution host separately. Set `DevTunnels:ExecutablePath` in
local host settings if the executable is not on PATH. Registration and template
apply do not start a tunnel or perform login.

C# programmatic declarations and launcher host builders share this API:

```csharp
var network = resources.AddDevTunnels("remote-access"); // Microsoft implementation
var exposure = network.ExposeEndpoint(website, "http");
network.ExposeEndpoint(secondary, "http", "secondary");
consumer.WithEndpointReference(exposure, "remote-website");
```

`website` and `consumer` are application builder handles. The development-tunnel network resource is
`cloudshell.networking.devTunnel`, provider `cloudshell.dev-tunnels`, class
`network`. `WithAnonymousAccess()` explicitly sets
`devTunnel.allowAnonymous` and `tunnel.access`; authenticated access is the default.
Use `WithRestrictedAccess()` or `WithPublicAccess()` for explicit access policy. The virtual
network owns a public HTTPS endpoint contract and an ordinary
`network.endpointMappings` definition targeting the website endpoint. No concrete
public URL is authored. The exposure handle carries the target, network, and
mapping ID used by `WithEndpointReference`.

ResourceDefinition/YAML uses the same provider attributes and existing network
mapping shape. C# helpers compile to those definitions. TypeScript/JavaScript, Java, Python, and Go launchers now provide equivalent
Dev Tunnels, virtual-network exposure, and consumer reference helpers. The [DevelopmentTunnels sample](../../samples/DevelopmentTunnels/README.md)
exports the complete template and includes the browser and consumer flow.

## Runtime and projection

Start the target applications, then use **Start tunnel** on the tunnel dashboard.
**Stop tunnel** closes every owned session, withdraws its observed URLs, preserves
the saved mappings, and leaves target applications running. Starting again creates
new temporary addresses. **Reconcile endpoint mappings** remains available. `IResourceEndpointMappingProvisioner` dispatches the
mapping to `DevTunnelEndpointMappingProvisioner`. `IEndpointTunnelRuntime` and
`IEndpointTunnelSession` isolate tunnel execution from mapping ownership. The CLI
adapter accepts only loopback HTTP(S) origins without path, credentials, query, or
fragment. It cannot reach a workload on the launcher's machine when the selected
Control Plane runs elsewhere.

Reconciliation reuses matching sessions. Changing a mapping or access mode replaces
the owned session. A background cleanup checks accepted graph state every second
and stops sessions whose mapping, target, or provider has been removed, or whose
access policy or mapping target has changed. Explicit reconciliation is required
to start a replacement. Host shutdown withdraws observations and disposes owned
sessions even if shutdown precedes the first background reconciliation.
Reserved sessions attach to an existing reservation. The adapter never modifies
or deletes its ports or access policy. Temporary sessions are owned by the CLI.

`IResourceEndpointMappingObservationSource` supplies current process-backed
observations. The graph-to-Resource Manager projection adds them to the target and
network resource alongside existing mappings. The existing domain API/client
mapping shape carries them to combined and split UI hosts. Generated endpoint
views can display the observed URL; no tunnel-specific API route is added.

The expanded resource list and dashboard Endpoints widget show all observed
addresses, including active tunnel URLs alongside local endpoints. Each address
has a link (for HTTP/HTTPS), a copy action, and an exposure label. Public describes
reachability, not anonymous access: restricted tunnels still require provider
authentication. Compact sidebar rows keep their existing concise presentation; their hover hints
include observed endpoints and the owning tunnel alongside status and tags.
Withdrawn tunnel observations disappear from these endpoint displays on refresh.

A process exit immediately removes its mapping from discovery/projection. CLI
startup is bounded (30 seconds by default); failures give a sanitized setup
message. Forwarding output may contain both port-based and hostname-based URLs; the runtime
prefers the standard HTTPS hostname URL and excludes the traffic inspector.
CLI stdout/stderr are drained but never forwarded into resource logs or
exceptions. Only the expected HTTPS `*.devtunnels.ms` forwarding URL for the
requested port is accepted. Secrets and tokens are not resource attributes.
Both the older `Hosting port ... at ...` output and the newer separate
`Connect via browser: ...` line are supported. The latter must contain the
requested port in its hostname; inspector addresses are never selected.

The adapter observes process liveness, not authoritative relay connection health.
A live CLI process reconnecting after a network interruption may still have its
last observed URL. This must not be interpreted as a successful reachability probe.
Stronger relay health and URL-change observation are follow-up work before this
provider is treated as fully connectivity-aware.

## Endpoint ownership and multiple mappings

The application owns its local endpoint contract. The tunnel owns each public
exposure and its mapping to a target resource/endpoint. Projecting the public URL
on both resources does not transfer endpoint ownership. The application shows
**Via remote-access** with a link to the tunnel; the tunnel shows each exposure
name → target resource and endpoint. Public addresses remain navigable/copyable,
and access labels distinguish **Sign-in required** from **Anonymous access**.
Stopped mappings remain visible on the tunnel as **Not forwarding**.

C# `ExposeEndpoint(resource, endpoint, name)` appends a named mapping. Omitting the
name generates an unused `public`, `public-2`, etc.; repeating the same target and
endpoint without a name reuses its mapping identity. Reusing an explicit name
replaces that exposure. Multiple temporary mappings use separate CLI sessions
under one logical tunnel resource. Reserved mode currently supports one mapping
and one matching reserved port; additional mappings are rejected.

The Microsoft provider supplies `startTunnel` and `stopTunnel` domain operations
through operation provider/projector contracts. Shared API/client action projection
and dashboard inline actions present them without browser-side CLI execution.
They do not assign workload lifecycle state or claim target health. Other providers
must implement equivalent ownership and stop semantics through domain operations,
with credentials retained behind their runtime boundary. Start reuses matching
sessions; stop is idempotent. A failed mapping can coexist with successfully hosted
mappings, which remain individually observable.

## Discovery and access

ASP.NET Core, JavaScript, Java, Go, and Python discovery resolvers can select the
observed public mapping through `discovery.endpointReferences`. Ordinary references
retain local resolution. Missing selected observations fail consumer startup
resolution instead of silently falling back. Restart consumers after a new public
URL is assigned; existing process environment variables cannot refresh in place.

Discovery provides an address, not credentials. Authenticated browser sharing is
the default. Machine callers need their own supported Dev Tunnels token flow or an
explicitly anonymous tunnel; target-application authorization is independent.
CloudShell does not currently issue or inject tunnel connect tokens. See
[Microsoft's CLI reference](https://learn.microsoft.com/en-us/azure/developer/dev-tunnels/cli-commands).

## Persistence, extension parity, and limits

Persist only desired definitions and provider settings. Temporary sessions and URLs
are host-local runtime observations and are recreated by explicit reconciliation.
Persisting or exporting a graph never allocates a public endpoint. A foreground
launcher owns its launched host lifetime; a launcher applying to a remote host does
not own that host's tunnel sessions.

Other tunnel providers can reuse the same configured mapping, observation source,
and discovery selection contracts. They must preserve target identity, stable
mapping IDs, provider ownership, credential-free observations, and cleanup. Shell
extensions use domain managers and projected mappings rather than CLI processes.
Provider-specific credential, protocol, and access capabilities must remain
explicit.

Known gaps: editing an exposure through a dedicated form, multi-port reserved
tunnels, creating/deleting reservations, remote backend forwarding, authoritative
relay connectivity, automatic consumer refresh/restart, and tenant ACL or
machine-token management. Creation supports UI and programmatic authoring;
activation uses **Start tunnel** or the network reconciliation action. Tests use fake sessions; live
public reachability requires an opt-in authenticated host and external browser.

## Cross-language authoring

All launchers provide the same exposure workflow:

| Language | Provider | Network | Exposure | Consumer reference |
| --- | --- | --- | --- | --- |
| C# | `AddDevTunnels` | `AddVirtualNetwork` | `ExposeEndpoint` | `WithEndpointReference` |
| TypeScript/JavaScript | `addDevTunnels` | `addVirtualNetwork` | `exposeEndpoint` | `withEndpointReference` |
| Java | `addDevTunnels` | `addVirtualNetwork` | `exposeEndpoint` | `withEndpointReference` |
| Python | `add_dev_tunnels` | `add_virtual_network` | `expose_endpoint` | `with_endpoint_reference` |
| Go | `AddDevTunnels` | `AddVirtualNetwork` | `ExposeEndpoint` | `WithEndpointReference` |

Each exposure takes its name, target resource handle, target endpoint name, and
provider handle, and returns a stable handle for consumer discovery. Each discovery
reference takes that handle and an alias. Anonymous access is opt-in through
`WithAnonymousAccess` or its language equivalent (Go requires an explicit bool).
Discovery aliases are unique per consumer, case-insensitively, and use up to 63
ASCII letters/digits with single internal hyphens. Discovery references do not add
startup dependencies. The shared fixture is
`Launchers/testdata/development-tunnel-parity.json`; Java's test script uses Python 3
for semantic JSON comparison. Export never starts a tunnel.

## URL lifetime and access configuration

URL lifetime and access are independent provider settings:

| Attribute | Values | Default |
| --- | --- | --- |
| `tunnel.urlMode` | `temporary`, `reserved` | `temporary` |
| `tunnel.reservationId` | Existing provider reservation ID/name, optionally cluster-qualified | Absent |
| `tunnel.access` | `restricted`, `public` | `restricted` |

A temporary URL is allocated when the mapping is reconciled, not when a template
is exported or saved. It can change on restart. A reserved URL attaches to the
configured reservation and preserves it when the session stops. The actual URL
is always a runtime observation; the reservation ID is not a literal URL.

```csharp
var sharing = resources.AddDevTunnels("sharing")
    .WithReservedUrl("my-website.euw")
    .WithRestrictedAccess();
// Or: .WithTemporaryUrl().WithPublicAccess()
```

TypeScript/Java use `withTemporaryUrl`, `withReservedUrl`, `withRestrictedAccess`,
and `withPublicAccess`. Python uses `with_temporary_url`, `with_reserved_url`,
`with_restricted_access`, and `with_public_access`. Go uses `WithTemporaryURL`,
`WithReservedURL`, `WithRestrictedAccess`, and `WithPublicAccess`. The compatibility
anonymous-access helper also updates the explicit access setting; the explicit
`tunnel.access` attribute takes precedence over legacy configuration.

For Microsoft Dev Tunnels, create the reservation separately, for example:

```sh
devtunnel user login
devtunnel create my-website
devtunnel port create my-website -p 5000 --protocol http
```

Use the returned reservation ID in CloudShell. A reserved tunnel must contain
exactly the one requested local port, with the matching protocol. Before hosting,
CloudShell checks the reservation and port JSON returned by the CLI. Its existing
access policy must match the requested restricted/public mode. Missing or unsupported
ACL information, deny/inverse rules, extra ports, and mismatches fail closed. No
fallback temporary tunnel is allocated. This is a startup check; out-of-band
provider policy changes are not continuously monitored. Configure a separate
tunnel network per reserved tunnel. The verified CLI version is
`1.0.2115+e16833f284`; live provider authentication and external reachability were
not exercised by the automated tests.

## Creating an exposure in the UI

1. In Resource Manager, create a **Development Tunnel**.
2. Select **Temporary URL** or **Reserved / persistent URL**. Reserved mode requires
   an existing reservation ID or name.
3. Select **Restricted — provider sign-in required** or explicitly opt into
   **Public — anonymous access**.
4. Select the local resource and its HTTP(S) endpoint. For temporary tunnels, use
   **Add endpoint mapping** for additional targets. Each target/endpoint must be
   available and unique. Review the template and create. Draft mappings survive
   backward/forward navigation and client-side draft serialization. The gallery
   works without target query parameters; endpoint shortcuts may preselect them.
5. Select **Start tunnel after creating** to activate it as part of this flow.
   For a saved-only definition, **Start tunnel** is available on its dashboard later. The endpoint view shows the observed URL.

Application resources also offer **Configure dev tunnel** in their **Endpoints**
view for HTTP(S) endpoints without a visible saved tunnel mapping. The shortcut
preselects the application, endpoint, and resource group, selects start-after-creation, and returns
to the application when done. A stopped tunnel still counts as configured. See
[Application development loop](application-development-loop.md) for related rebuild
actions and planned walkthrough guides.

The wizard creates one tunnel network definition through `IResourceTemplateManager`.
Its public endpoint and mapping belong to that same resource; the mapping selects
the network itself as the provider resource.
It does not execute CLI commands in the browser or start a tunnel during preview.
The server validates configuration again. Public internet reachability
(`ResourceExposureScope.Public`) is independent of anonymous authorization.

## Tunneling CloudShell itself

The local development distribution registers its authenticated WebUI endpoint after
the web server starts. It appears as **CloudShell itself** in the tunnel target list.
No tunnel is opened merely by registering this target. The target uses the actual
bound loopback address, and a host-local readiness guard prevents a saved stale
address from being tunneled when that host is not ready. A configured default
authentication scheme is required; CloudShell's normal authentication middleware
and permissions remain in effect.

For startup activation, put this in the launcher's host settings file:

```json
{
  "DevTunnels": {
    "CloudShell": {
      "Enabled": true,
      "UrlMode": "temporary",
      "Access": "restricted"
    }
  }
}
```

Pass an absolute host-settings path using C# `HostSettingsPath`, TypeScript
`hostSettingsPath`, Python `host_settings_path`, Java `withHostSettingsPath(Path)`,
or Go `HostSettingsPath`. Python and Go also accept `--host-settings`; C# already
supports that command-line option. These options are forwarded to the launched
host as `CloudShell:HostSettingsPath`.

For a reserved URL,
set `UrlMode` to `reserved` and add `ReservationId`. With multiple bound loopback
addresses, set `LocalAddress` to the exact address to expose. This setting must
match an actual server binding; arbitrary target addresses are not accepted.
The C# foreground launcher also supports:

```csharp
var app = CloudShellDistributedApplication.CreateBuilder("my-app", args);
app.WithCloudShellTunnel(new("reserved", "my-shell.euw", "restricted"));
await app.LaunchAsync(); // use --run to launch the configured host
```

The fluent setting applies to foreground `RunAsync`/`--run`; template export and
applying to an existing host do not change that host's own exposure settings.
The generated `CloudShell remote access` network owns the same provider-backed
mapping as other resources. Shutdown stops the session and withdraws its observation;
reserved identities survive. Disabling startup activation does not delete saved
resource definitions.

Custom combined hosts register `UseDevTunnels()` and
`builder.AddCloudShellTunnelTarget()`, and call `app.UseForwardedHeaders()` before
CloudShell authentication middleware. The extension enables forwarded scheme
handling using ASP.NET Core's default trusted loopback proxies; do not broaden
proxy trust for this workflow. The CLI preserves the original Host and Origin.
External identity providers still need callback URLs configured for the chosen
public origin; a reserved URL is usually preferable for those callbacks.

A combined host exposes the routes sharing its WebUI listener, including its
Control Plane APIs, under their existing authorization. A separately hosted
Control Plane is not automatically tunneled. Remote browser sign-in, redirects,
and Blazor reconnection need an authenticated external-browser smoke test for
the selected identity provider before relying on remote management.

Tunnel providers advertise `networking.developmentTunnel` so application shortcuts
can recognize configured mappings without requiring a live public URL.

### Container application shortcuts and provider availability

Container apps use the same **Endpoints → Application exposure → Configure dev
tunnel** shortcut for each unconfigured HTTP(S) endpoint. Target the container
application's stable service endpoint, not an individual replica. Start the
application and ensure that endpoint is reachable from the Control Plane host
before starting the tunnel.

The shortcut and Development Tunnel gallery entry appear only when the connected
Control Plane advertises `cloudshell.networking.devTunnel` in its definition
schema catalog. Installing the UI extension alone does not install the runtime
provider; the host must opt in with `UseDevTunnels`. Catalog failures offer retry
rather than an unverified setup link. These checks use `IResourceTemplateManager`,
so split UI/Control Plane hosts check the destination rather than local UI DI.

UI extensions may opt a resource-type contribution into this gallery behavior
with `requiresResourceDefinitionSupport: true` on `AddResourceType`. Matching is
by resource type ID; legacy contributions retain their existing gallery behavior.
This availability check is a presentation affordance: normal template apply and
resource-action authorization still enforce creation and activation.

## Provider extensibility and compatibility

Development Tunnel is a network concept; Microsoft Dev Tunnels is the first
implementation (`cloudshell.dev-tunnels`). The existing type ID
`cloudshell.networking.devTunnel` is retained for template compatibility. New
wizard flows create one network, not an implementation resource plus a second
logical network. Existing two-resource templates remain supported and are not
rewritten automatically.

`AddDevelopmentTunnel(name, providerId)` selects a provider explicitly;
`AddDevTunnels(name)` is the Microsoft convenience API. A standalone tunnel
network can expose multiple target endpoints. Named `ExposeEndpoint` calls author
independent mappings; its builder overload returns an `EndpointExposureHandle` for
consumer discovery. Reusing an explicit exposure name replaces that mapping. Set resource IDs before authoring mappings.

Provider packages can register the common schema with
`AddDevelopmentTunnelResourceType()` without registering Microsoft's CLI runtime.
They implement `IResourceEndpointMappingProvisioner` and
`IResourceEndpointMappingObservationSource`, matching their provider ID, and
register the graph endpoint reconciler and Resource Manager integration. Shared
virtual-network operation and endpoint projection providers recognize the
`networking.virtualNetwork` capability rather than a single concrete type ID.
An explicitly selected self-provider mapping is dispatched to the runtime;
implicit logical-network mappings retain their non-provisioning behavior.

Providers own credentials, supported URL/access policies, validation, session
lifecycle, and additional configuration/UI contributions. They must fail closed
for unsupported policies, withdraw stopped observations, and stop owned sessions
on shutdown. Credentials and transient URLs must not be persisted in desired
resource definitions. The standard mapping projection supplies API/client,
dashboard, list, and endpoint views without vendor-specific transport DTOs.

The built-in creation UI currently supports Microsoft Dev Tunnels and identifies
that provider explicitly. A future ngrok integration must register its runtime
and provider-owned creation options; it must not be routed to Microsoft's CLI.
Non-C# SDK helpers still author the compatible separate-provider/network form;
standalone tunnel convenience helpers for those SDKs remain follow-up work.

## Live sample verification

The dedicated [DevelopmentTunnels sample](../../samples/DevelopmentTunnels/README.md)
is the repeatable manual check for provider forwarding and endpoint presentation.
On 2026-12-10, testing against Microsoft CLI `1.0.2214+1f0bfebb14` verified:

- Export and template apply, website startup, and explicit tunnel reconciliation.
- Restricted access: an unauthenticated HTTPS request received a sign-in redirect
  (302); a request with a connect token received 200 and the website's exact hello
  response. The token was held only in memory, never saved in a resource or log.
- The observed HTTPS URL appeared alongside the local address in the expanded
  resource list and website dashboard, with hyperlinks and copy actions, in light
  and dark mode.
- Removing the mapping stopped the owned CLI session, withdrew the public URL
  from the API and refreshed resource list, and left the local website running.

This verifies traffic through the real relay from the execution machine. It does
not cover a separate device/network, interactive browser sign-in, reserved URL
attachment, or tunneling CloudShell's own authenticated UI. Those remain explicit
manual checks; they are not implied by the unit tests.

The sample uses a target dependency so operation resolution includes the website
when reconciling its mapping. Hand-authored templates must likewise include the
target in `dependsOn`, as with other virtual-network mappings.

During this run, macOS filesystem watcher registration stalled application and
test-host startup. Running the isolated host with
`DOTNET_USE_POLLING_FILE_WATCHER=1` avoided that local issue. This is a diagnostic
workaround, not a tunnel requirement. Wait for the local hello response before
testing forwarding; a running process or observed tunnel URL alone does not
prove that the HTTP application is ready.

### Multiple-mapping live check (2026-12-10)

The sample's website and secondary target were started on ports 5281 and 5283.
Dashboard **Start tunnel** created two restricted sessions; authenticated requests
to both observed URLs returned HTTP 200 and the expected hello response. Dashboard
**Stop tunnel** withdrew both URLs while both targets remained Running. Light and
dark dashboard layouts and a narrow viewport were inspected. Routine regression
coverage checks stop/start reuse, preserved definitions, endpoint ownership labels,
and creation-draft round trips. Reserved multi-port hosting remains unsupported.

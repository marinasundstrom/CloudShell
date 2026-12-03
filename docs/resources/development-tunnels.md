# Development tunnels

Development tunnels expose local HTTP(S) resource endpoints through a public
provider URL. The first implementation uses Microsoft's `devtunnel` CLI and
creates temporary sessions. The Control Plane owns runtime execution; launchers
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
var provider = resources.AddDevTunnels("sharing");
var network = resources.AddVirtualNetwork("remote-access");
var exposure = network.ExposeEndpoint("website-public", website, "http", provider);
consumer.WithEndpointReference(exposure, "remote-website");
```

`website` and `consumer` are application builder handles. The provider resource is
`cloudshell.networking.devTunnel`, provider `cloudshell.dev-tunnels`, class
`infrastructure`. `WithAnonymousAccess()` explicitly sets
`devTunnel.allowAnonymous`; authenticated access is the default. The virtual
network owns a public HTTPS endpoint contract and an ordinary
`network.endpointMappings` definition targeting the website endpoint. No concrete
public URL is authored. The exposure handle carries the target, network, and
mapping ID used by `WithEndpointReference`.

ResourceDefinition/YAML uses the same provider attributes and existing network
mapping shape. C# helpers compile to those definitions. TypeScript/JavaScript, Java, Python, and Go launchers now provide equivalent
Dev Tunnels, virtual-network exposure, and consumer reference helpers. The [DevelopmentTunnels sample](../../samples/DevelopmentTunnels/README.md)
exports the complete template and includes the browser and consumer flow.

## Runtime and projection

Start the target application, then invoke the network's existing **Reconcile
endpoint mappings** action. `IResourceEndpointMappingProvisioner` dispatches the
mapping to `DevTunnelEndpointMappingProvisioner`. `IEndpointTunnelRuntime` and
`IEndpointTunnelSession` isolate tunnel execution from mapping ownership. The CLI
adapter accepts only loopback HTTP(S) origins without path, credentials, query, or
fragment. It cannot reach a workload on the launcher's machine when the selected
Control Plane runs elsewhere.

Reconciliation reuses matching sessions. Changing a mapping or access mode replaces
the owned session. A background cleanup checks accepted graph state every second
and stops sessions whose mapping, target, or provider has been removed, or whose
access policy or mapping target has changed. Explicit reconciliation is required
to start a replacement. Host shutdown stops owned sessions. The adapter does not
attach to, modify, or delete an existing user-created tunnel.

`IResourceEndpointMappingObservationSource` supplies current process-backed
observations. The graph-to-Resource Manager projection adds them to the target and
network resource alongside existing mappings. The existing domain API/client
mapping shape carries them to combined and split UI hosts. Generated endpoint
views can display the observed URL; no tunnel-specific API route is added.

A process exit immediately removes its mapping from discovery/projection. CLI
startup is bounded (30 seconds by default); failures give a sanitized setup
message. Forwarding output may contain both port-based and hostname-based URLs; the runtime
prefers the standard HTTPS hostname URL and excludes the traffic inspector.
CLI stdout/stderr are drained but never forwarded into resource logs or
exceptions. Only the expected HTTPS `*.devtunnels.ms` forwarding URL for the
requested port is accepted. Secrets and tokens are not resource attributes.

The adapter observes process liveness, not authoritative relay connection health.
A live CLI process reconnecting after a network interruption may still have its
last observed URL. This must not be interpreted as a successful reachability probe.
Stronger relay health and URL-change observation are follow-up work before this
provider is treated as fully connectivity-aware.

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

Known gaps: dedicated create/edit UI, provider stop/restart actions, persistent or
attached tunnel identities, remote backend forwarding, authoritative relay connectivity, automatic consumer refresh/restart, and tenant
ACL or machine-token management. The current workflow uses template/programmatic
authoring and the network reconciliation action. Tests use fake sessions; live
public reachability requires an opt-in authenticated host and external browser.

## Cross-language authoring

All launchers provide the same temporary exposure workflow:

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

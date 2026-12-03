# Development tunnels

## Status

- Status: In progress
- Strategy fit: High; lets developers share local websites and connect resources
  through explicitly selected public endpoints.
- Canonical feature docs: [Networking](../../networking.md),
  [Service discovery](../../service-discovery.md), and
  [Launchers](../../launchers-and-app-hosts.md).
- Remaining action: implement common endpoint-exposure behavior with Microsoft
  Dev Tunnels, launcher authoring, and explicit discovery selection.
- Out of scope: production ingress guarantees, arbitrary TCP/UDP forwarding,
  automatic exposure of the CloudShell UI or Control Plane, and additional
  tunnel implementations in the first slice.

The explicit discovery selection foundation is implemented; see
[Service discovery](../../service-discovery.md#explicit-observed-endpoint-selection)
for the current contract. Tunnel runtime and full authoring parity remain pending.
The remaining design below covers remote browser access and resource discovery.

## Resource and provider model

Use a normal network resource with network-owned frontend endpoints and configured
mappings to named endpoints on other resources. Select an explicit provider
resource for each mapping. Keep the application's local endpoint and its tunnel
address as separate topology mappings of the same target endpoint.

The shared provider boundary is endpoint exposure, building on
`IResourceEndpointMappingProvisioner` and the graph endpoint-mapping reconciler.
Do not create a Dev Tunnels-only endpoint or discovery model. Microsoft Dev
Tunnels is the first concrete, commonly available implementation. Other providers
must be able to implement the same contract with their own runtime and credentials.

The common contract must express:

- Stable network, mapping, provider, target resource, and target endpoint IDs.
- Desired public HTTP(S) exposure and an explicit provider/access-policy reference.
- An observed, credential-free public address, connectivity state, and diagnostics.
- Idempotent reconciliation, removal, cancellation, and ownership-aware cleanup.
- Capabilities and unavailable reasons for unsupported protocols or access modes.

The current provisioner accepts a provisioning context and returns procedure
signals. It does not by itself establish the full observation, disconnect, or
removal contract needed here. Extend the owning domain/runtime boundary where
necessary; do not hide those gaps in a UI component or launcher process.

The provider resource owns tunnel configuration, credential references, session
state, and lifecycle. The network owns the configured source-to-target mapping.
The Control Plane validates relationships and permissions and coordinates
reconciliation. The UI uses domain managers and projected capabilities. A logical
network remains without synthetic lifecycle state; the tunnel runtime has its own
observed state.

## Desired and observed data

Author declarations using existing `network.endpoints` and
`network.endpointMappings` graph shapes and provider references. Provider-specific
configuration includes an optional existing tunnel identifier and access policy;
credentials stay behind protected host/provider configuration or secret references.
Final resource type and provider IDs must follow the repository's naming rules.

Project the actual provider-assigned URL through `ResourceEndpointNetworkMapping`.
Preserve the network/provider IDs and relationship to the target endpoint. Make
the exposure discoverable from both the network and target resource without
creating a second application endpoint identity. Never synthesize a tunnel URL
from its intended name or export a runtime URL as desired state.

Start with HTTP and HTTPS target endpoints reachable from the provider execution
host, including published container ports. Resolve the local target mapping
explicitly; never select the public tunnel itself as its own backend. Reject
ambiguous targets, unsupported protocols, missing providers, and routing cycles.
For split hosting, localhost means the provider execution host, not the browser
or launcher machine. Remote workload forwarding needs an explicitly reachable
mapping; remote agents are deferred.

## Launcher host builders and authoring parity

Launcher host builders must let developers declare the provider, network exposure,
and discovery selection using resource handles. Launchers emit ResourceDefinitions
inside a ResourceTemplate; they do not host the tunnel or invoke its runtime.
The selected Control Plane distribution installs the provider and runtime adapter.
A missing runtime produces a readiness diagnostic rather than an implicit install.

The intended authoring sequence is:

1. Declare the website or API and its local HTTP endpoint.
2. Declare a Dev Tunnels provider resource with its access policy.
3. Declare a network frontend and map it to that application endpoint through the
   selected provider, retaining a reusable exposure handle.
4. Optionally reference that exposure from a consuming resource for discovery.
5. Set startup dependencies and auto-start policy explicitly where needed.

Illustrative builder syntax only; these helper names are not implemented:

```csharp
var app = CloudShellDistributedApplication.CreateBuilder("demo", args);
// website and consumer are application resource handles declared in app.Resources.
var tunnels = app.Resources.AddDevTunnels("sharing");
var network = app.Resources.AddNetwork("remote-access");
var publicWebsite = network.ExposeEndpoint(
    "website-public", website, endpointName: "http", provider: tunnels);

consumer.WithServiceDiscovery()
    .WithEndpointReference(publicWebsite, alias: "remote-website");
```

The equivalent C#, TypeScript/JavaScript, Java, Python, Go, and YAML declarations
must emit semantically equivalent definitions, including endpoint references,
provider selection, access configuration, and discovery selectors. Keep helper
names idiomatic. Generic definition authoring remains available; convenience
builders cannot maintain a separate configuration model. Template export must be
side-effect-free and must not authenticate, allocate, or connect a tunnel.

Current gaps include basic-only network builders in language launchers and
resource-level discovery references that cannot express this exposure selection.
Launcher parity is acceptance work, not an implication that these helpers exist.

## Service discovery

Tunnel-backed endpoints participate in ordinary resource-to-resource discovery
when a consumer explicitly selects them. Discovery references need a stable target
endpoint plus a network/mapping selector, or an equivalent exposure handle. A
public-exposure flag alone is insufficient when several public mappings exist.

- Preserve existing local discovery behavior for references without a selector.
  Adding a tunnel must not silently reroute local consumers through the internet.
- Resolve the selected observed mapping, not an address reconstructed from the
  endpoint request's host and port. Use the public mapping's actual scheme.
- Give the consumer a stable discovery alias independently of the changing URL.
  Avoid alias/protocol-key collisions when local and public references coexist.
- If a selected tunnel is unavailable, report it as unresolved. Do not silently
  substitute a local endpoint or publish a stale address as healthy.
- Keep references separate from startup dependencies. Where startup requires a
  live public URL, readiness must include the provider session and target mapping.
- Discovery locates an endpoint; it does not grant application or tunnel access.
  Authenticated browser sharing does not imply a machine caller can authenticate.
  A service caller needs a provider-supported credential flow or explicitly
  configured anonymous tunnel access, plus any target application credentials.
  Never place access tokens into discovery URLs or environment-variable addresses.

Existing developer discovery is primarily startup environment projection. The
JavaScript graph resolver, for example, constructs addresses from endpoint
requests; merely adding an observed tunnel mapping will not make it discoverable.
Introduce shared mapping-selection semantics across application providers rather
than special-casing Dev Tunnels in each language resolver.

On URL change, update observations and invalidate old discovery resolution. For
consumers receiving startup environment variables, report that restart/reconcile
is required and regenerate configuration on the next start. Do not promise live
updates to already-running processes. Automatic restart requires explicit policy;
a future live configuration mechanism can provide refresh without restart.
Stable tunnel identity can reduce URL churn but does not eliminate disconnects.

Future DNS/registry discovery can consume the same mapping contract. This slice
does not require implementing a network-wide discovery service or federation
between otherwise unrelated Control Planes.

## Runtime, access, and persistence

Microsoft Dev Tunnels supports authenticated access by default and explicitly
configured anonymous access. Public reachability is separate from authentication.
Use authenticated sharing by default and require explicit anonymous intent in the
resource definition. Keep Microsoft account/tenant ACL details provider-owned.
See [Microsoft's security documentation](https://learn.microsoft.com/en-us/azure/developer/dev-tunnels/security).

Use a provider runtime adapter over the SDK or supervised CLI. Choose the concrete
mechanism in the implementation spike after checking cross-platform lifecycle,
structured URL observation, authentication, and cancellation behavior. Host login
must be explicit setup; a background resource action must not hang waiting for an
interactive login. Diagnose missing credentials, unavailable runtime, denied
access, unreachable target, expiration, and disconnected sessions without leaking
provider output that contains credentials.

Reconciliation must handle multiple mappings without stopping unaffected routes.
Track ownership per environment, provider resource, and mapping. On mapping removal
or provider shutdown, withdraw its active observations and discovery availability.
Stop only owned sessions; delete only remotely allocated objects owned by this
resource. An attached pre-existing tunnel must survive resource deletion unless
an explicit supported ownership policy says otherwise.

Persist desired mappings, non-secret provider settings, ownership identifiers,
and credential references through the established persistence path. Runtime
process handles and live URLs remain observations. Re-observe after restart;
persisting a graph does not itself authorize starting a public tunnel. Foreground
launcher shutdown stops sessions in the host it owns; applying to a remote Control
Plane does not give the launcher ownership of that host's tunnel lifetime.

## API, UI, and extension parity

API/client projections must retain topology mappings, selected discovery
references, connectivity diagnostics, and capability-based action affordances.
Use existing resource/template and action APIs; introduce additional DTO fields
only for established domain changes. Ensure combined and split hosts behave alike.

Resource Manager must support creating/editing exposure, choosing a provider and
target endpoint, configuring access, and selecting exposure for discovery.
Show the public link, access mode, target, provider state, and actionable failures
from network and application views. Open/copy commands use observed URLs only.
Shell extensions consume the same resource projection and managers; they do not
manage sessions or credentials. Provider UI supplements common endpoint controls
with provider-specific settings.

Additional providers and language SDKs must meet the same authoring, validation,
projection, discovery, security, diagnostics, persistence, lifecycle, and cleanup
contract. Unsupported capabilities must be explicit, including machine access,
stable identifiers, protocol coverage, and refresh behavior.

## Delivery and acceptance

1. Define mapping observation/removal and explicit discovery-selection contracts;
   cover validation, projection, alias collisions, and unavailable selections.
2. Implement Dev Tunnels resource contribution and runtime adapter, register it in
   the local development distribution, and verify ownership-aware lifecycle.
3. Add launcher builders and YAML round trips across supported languages, with a
   shared expected graph fixture proving semantic parity.
4. Connect application discovery resolvers and API/client projections; prove local
   default selection, explicit public selection, disconnect, URL change, and
   restart-required behavior without credential leakage.
5. Add Resource Manager authoring and a sample with a local website and a consumer
   explicitly discovering its public endpoint. Include authenticated browser access
   and a documented supported service authentication/access configuration.

Use fake provider/runtime observations for routine tests. Keep live Dev Tunnels
checks opt-in integration tests with explicit credentials and cleanup. Validate
public reachability from outside the forwarding host in the live proof. Run the
repository verification baseline for implementation and sample changes.

Move implemented contracts into Networking, Service Discovery, and Launchers docs
as each slice lands. Remaining open decisions are the SDK versus CLI adapter,
precise discovery-reference serialization, and the observation invalidation API;
none may be replaced by launcher-owned runtime behavior.

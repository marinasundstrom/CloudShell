# Development tunnels

## Status

- Status: Partially implemented
- Strategy fit: High; supports remote browser access and explicit resource discovery.
- Canonical feature docs: [Development tunnels](../../resources/development-tunnels.md),
  [Networking](../../networking.md), [Service discovery](../../service-discovery.md),
  and [Launchers](../../launchers-and-app-hosts.md).
- Remaining action: extend lifecycle management, reservation ownership, and live verification.
- Out of scope: production ingress guarantees, arbitrary TCP/UDP forwarding, and
  automatic exposure of the CloudShell UI or Control Plane. Explicit remote
  management of the CloudShell WebUI is in scope.

The common mapping selector, five language application resolvers, five-language launcher
helpers, temporary Dev Tunnels CLI runtime, observed API/UI projection, and a
website/consumer sample are implemented. The feature specification owns their
contracts and limitations; ADR-20261203-002 records the architectural direction.

## Remaining slices

Temporary/reserved selection and restricted/public access now have launcher
helpers and a Resource Manager creation wizard. Reserved mode attaches to an
existing reservation and checks its single port and access policy. The local
combined host can register its authenticated WebUI as a target and activate an
exposure at startup through host settings or the C# foreground launcher. See the
[feature specification](../../resources/development-tunnels.md) for APIs, setup,
configuration, lifecycle, and security limits.

1. Observe relay connectivity independently of process liveness and withdraw
   unavailable observations. Report consumer restart/reconcile needs.
2. Add a dedicated mapping editor and multi-port reserved hosting. Creation now
   supports multiple temporary mappings; dashboard start/stop preserves definitions.
3. Add provider-owned reservation creation/deletion with explicit ownership,
   protected credentials, and cleanup semantics. Attached reservations remain
   externally managed. Add richer supported ACL/token policy evaluation.
4. Extend opt-in live tests through reserved CLI JSON output, external browser
   authentication, redirects, Blazor reconnect, and provider policy changes.
   Current automated tests do not establish external reachability.
5. Generalize startup activation beyond CloudShell's own target and extend
   explicit self-tunneling helpers beyond the C# foreground launcher. Other
   launchers currently use the shared host-settings file for this setting.
6. Add lifecycle tests for host restart, target port changes, deletion, and
   reservation reuse, including API/client observation and UI edit flows.

Standalone C# tunnel networks and the creation wizard now use a single network
resource. Existing separate provider/network declarations remain supported.
Non-C# standalone convenience APIs remain to be added; see the
[provider contract](../../resources/development-tunnels.md#provider-extensibility-and-compatibility).

## Provider parity requirements

Future providers use the same endpoint identity, network-owned mapping, observations,
and explicit discovery selector. They must document protocols, target topology,
access modes, connectivity signals, persistence, lifecycle, diagnostics, and refresh
behavior. Anonymous access is explicit and independent of public reachability.
Credential-bearing URLs are never accepted as discovery values.

Startup environment consumers require restart/reconciliation after URL changes.
References remain distinct from startup dependencies; ordinary local discovery
must not be rerouted just because a public mapping exists. Remote agents,
network-wide registries, and cross-Control Plane discovery are separate work.

# Development tunnels

## Status

- Status: Partially implemented
- Strategy fit: High; supports remote browser access and explicit resource discovery.
- Canonical feature docs: [Development tunnels](../../resources/development-tunnels.md),
  [Networking](../../networking.md), [Service discovery](../../service-discovery.md),
  and [Launchers](../../launchers-and-app-hosts.md).
- Remaining action: add explicit temporary/reserved URL configuration and the management workflow.
- Out of scope: production ingress guarantees, arbitrary TCP/UDP forwarding, and
  automatic exposure of the CloudShell UI or Control Plane. Explicit remote
  management of the CloudShell WebUI is in scope.

The common mapping selector, five language application resolvers, five-language launcher
helpers, temporary Dev Tunnels CLI runtime, observed API/UI projection, and a
website/consumer sample are implemented. The feature specification owns their
contracts and limitations; ADR-20261203-002 records the architectural direction.

## Remaining slices

1. Observe relay connectivity independently of process liveness. Prefer a structured
   SDK connection-state and URL observation contract if the CLI cannot provide it.
   Withdraw unavailable observations and report consumer restart/reconcile needs.
2. Add explicit provider stop/restart actions and Resource Manager create/edit flows
   for exposure and discovery selections. Keep execution behind domain managers.
3. Add a shared URL choice to launcher and UI authoring: temporary provider-assigned
   URL or reserved/persistent URL backed by a provider reservation/name. Keep URL
   intent separate from activation (on demand or at CloudShell startup). Persist
   desired configuration, not temporary observed URLs; keep reservations when a
   session stops. Distinguish provider-owned reservations from attached identities.
   Unsupported reservation capabilities must be diagnosed, never silently replaced
   by a temporary URL.
4. Support an explicit CloudShell WebUI target in launcher host configuration and
   the UI, using the same providers, URL lifetime choice, and activation settings.
   Resolve the actual bound WebUI endpoint after host readiness; do not model
   the running shell as an application that the tunnel must start. In split
   hosting, exposing the WebUI must not implicitly expose the Control Plane.
   Preserve CloudShell authentication/authorization, validate remote sign-in
   callbacks and Blazor connections, and stop the session with its execution host.
5. Expose access policy separately from URL lifetime in both authoring surfaces:
   restricted/authenticated by default, public/anonymous only by explicit opt-in.
   A public internet address is not evidence of anonymous access. Show the effective
   provider policy, including policy inherited from an attached reservation, and
   diagnose unsupported restrictions instead of silently widening access. CloudShell
   remote management must retain application authentication and permissions.
6. Extend tests through full template apply, network action execution, API/client
   observation, mapping edits, target port changes, deletion, and shutdown. Keep
   external Dev Tunnels access opt-in; validate public access from another network.
7. Add persistent/attached tunnel identities and provider-specific ACL/token support
   only with explicit ownership, protected credentials, and cleanup semantics.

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

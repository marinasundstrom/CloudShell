# Tenant environments

## Status

- Status: Partially implemented; validated catalog and destination-bound client bundles available, UI switching not implemented.
- Strategy fit: High; a business can manage several environments with independent Control Planes.
- Canonical current behavior: [Hosting](../../hosting-model.md), [authentication](../../authentication-and-authorization.md), [persistence](../../persistence.md), and [resource metadata](../../resource-metadata.md).
- Remaining action: implement membership/access policy and route/provider-view binding, then the switcher and remaining editor guard adoption.
- Out of scope: multiple environments inside one Control Plane, multi-tenant Control Planes, automatic Control Plane provisioning, billing, and cross-environment resource sharing.

## Deployment model

Local development normally uses one environment with no switching. Shared
on-premise installations are the target for switching between Test, Staging,
Production, or other environments. Show a switcher only when multiple authorized
connections are available. The opt-in catalog foundation is documented under
[Environment connections](../../hosting-model.md#environment-connections).

A tenant owns one or more named environments. **Each environment has its own
Control Plane**, resource inventory, persistent data, provider/runtime ownership,
and operational data. One environment is the simplest installation. Development
and Production are arbitrary display names, independent of the ASP.NET Core host
environment used to configure an application process.

The independently deployable WebUI can offer access to several environments.
Changing environment selects another Control Plane connection; it does not change
a global environment variable or filter a shared Control Plane inventory. A
combined development host remains a valid single-environment deployment.

Keep stable tenant and environment IDs separate from mutable display names and
connection URLs. Resources retain their existing environment-local IDs. UI caches,
drafts, bookmarks, and connection state use the environment ID alongside resource
IDs so identical resource names in different environments cannot collide.

## Identity and access

Users have stable identities and explicit tenant membership. Email is the familiar
sign-in/invitation address, not the immutable user key. Matching an email domain
must not automatically grant membership. External accounts retain a trusted issuer
and subject binding; changing an email cannot transfer membership.

Tenant membership does not automatically authorize every environment. The catalog
shows accessible destinations, and every destination Control Plane independently
authorizes the caller and resource operation. Hiding an entry is not enforcement.
A shared identity provider can give users consistent sign-in across environments
without sharing resource stores. Do not copy passwords or assume that a token
issued for one audience is valid for another Control Plane.

The first catalog can be administrator-configured. This does not require a new
central management Control Plane or automatic deployment service. Persisted
membership and environment administration can evolve behind domain contracts;
the UI must not become the authority for access decisions.

## Current implementation audit

| Surface | Current behavior | Required change |
| --- | --- | --- |
| Heading | `ShellTopbar` reads display options or the ASP.NET host environment | Display the selected catalog entry and provide a chevron trigger |
| Remote connection | `RemoteControlPlaneOptions` has one `BaseAddress` and credential configuration | Resolve an immutable destination-specific connection |
| Remote DI | Existing `AddRemoteControlPlane` remains unchanged; the opt-in environment factory creates separate bound bundles | Wire UI managers to a selected bundle after access checks; never mutate global options |
| Persistence | Registrations/groups have environment-local IDs; operational tables have no environment column | Retain separate stores per environment, rather than adding shared multi-environment database partitioning |
| Tag palette | One `resource-tag-colors.json` per Control Plane data directory | Keep it local to the environment and refresh palette state on switching |
| Discovery | `ResourceEnvironmentScope` supplies instance/environment labels, not authorization | Align labels with stable environment identity; keep instance identity distinct |
| Runtime recovery | Recovery and ownership are host-driven | Keep environment-specific data roots, journals, and ownership when hosts share a machine or container daemon |

This audit does not establish that several Control Planes can safely share a data
directory or provider backend. They must use independent stores and runtime
ownership. Shared physical container hosts require labels, names, leases, ports,
and paths that prevent one environment from adopting or stopping another's work.
Existing workloads must not be renamed or restarted merely to add the catalog.

## Connection contract

The environment catalog describes stable ID, display name, tenant identity, and
an administrator-controlled Control Plane endpoint. Credential material is kept
server-side and never included in browser catalog responses, URLs, diagnostics,
or exported resource templates. Only registered destinations may be selected;
a query parameter must not turn the shell into an arbitrary authenticated proxy.

Each operation captures its destination and credential binding. Switching cannot
retarget a submitted operation or mutate an existing HTTP client's base address.
Token caches must distinguish destination, authority, audience, and principal.
Prevent authenticated redirects from forwarding credentials to a different host.

All environment-dependent services switch together: resource and template managers,
logs/traces/metrics, usage, notifications, settings, tag palettes, and provider
views. The in-process default must not remain active behind a remote-looking
heading. Remote provider views need declared availability and must not silently
invoke local provider services for the selected remote environment.

Extend the existing domain manager/client boundary rather than exposing generated
HTTP clients to views. Launchers and language SDKs continue to target a concrete
Control Plane. Template application binds to the selected destination; imported
metadata cannot override connection or tenant authority. Review shows the target
before apply.

## Navigation and unsaved work

The shared route/panel guard and initial editor coverage are implemented; see
[unsaved navigation protection](../../hosting-model.md#unsaved-navigation-protection).
Remaining work includes other custom editor adoption and environment switching.

Turn the environment heading into a keyboard-accessible button with a chevron.
List authorized environments and mark the active choice. The single-tenant UI
needs no tenant selector. Represent environment selection in bookmarks and keep
it local to each browser tab, not a mutable process-wide or user-wide current value.

Check unsaved work before committing a switch. Use the same dirty-state contract
for normal navigation, browser history, environment switching, and sign-out.
Offer Stay and Discard and leave; failed saves retain both the draft and current
environment. Reload/external navigation uses browser unload confirmation.

Wizard drafts and editor state are keyed by user, tenant, environment, resource/type,
and draft ID. Preserve safe drafts when returning, without storing secrets in
browser storage or silently applying a draft to another environment. Clear
user-specific drafts and subscriptions on sign-out.

After an accepted switch, cancel old subscriptions, invalidate destination-specific
page state, and ignore late responses from the previous connection. Open the new
environment inventory rather than assuming an identically named resource is the
same workload. Show an unavailable destination honestly; never silently fall back
to the old Control Plane while displaying the new environment name. Ongoing
operations remain owned by their original Control Plane.

## Implementation slices and acceptance checks

The catalog and client-bundle contract are implemented and documented in
[Hosting](../../hosting-model.md#destination-bound-clients). Tests cover concurrent
destinations/callers, in-flight operations, denied and cancelled connection creation,
shared transport disposal, scopes, redirects, and cookies. No built-in tenant
access policy or UI selection exists yet.

1. Stable local tenant/environment identity and administrator-configured catalog;
   destination validation and explicit membership/access contracts. Preserve the
   existing single-environment combined host as the default configuration.
2. Destination-bound remote connection factory and scoped domain managers. Verify
   two Control Planes containing identical resource IDs, credential separation,
   concurrent users/tabs, unavailable endpoints, and no global option mutation.
3. Shared unsaved-navigation guard and route-aware switcher. Verify Stay, discard,
   failed save, Back/Forward, refresh, draft restoration, and rapid switching in
   both light and dark mode and at narrow widths.
4. Provider views, settings, palettes, telemetry, notifications, and runtime audit.
   Verify each view reaches the selected Control Plane; check shared-machine
   container/process ownership and recovery without duplicate adoption.

Expose switching only when the selected views and commands are consistently
bound to their destination. Keep unsupported remote provider views explicit.
Move completed contracts to feature documentation as implementation lands.

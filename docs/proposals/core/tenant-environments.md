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

## Tenant branding and environment indicators

The first host-scoped configuration slice is described in the
[environment customization guide](../../environment-customization.md). Tenant
inheritance, switching, and persisted administration remain proposed.

Proposed behavior: tenant branding provides a shared identity, while optional
per-environment overrides make destinations visually distinct. Branding must also
work for a single-environment host without requiring a tenant selector.

Resolve each field in this order: CloudShell defaults, tenant branding, then the
selected environment override. An omitted override inherits; resetting a field
restores inheritance. Keep an explicit removal distinct from inheritance for
optional assets or banners. Preserve existing host display settings as the
single-environment compatibility input, with precedence documented when the
configuration contract is implemented.

Tenant branding includes a display name, logo (with light/dark variants and text
fallback), and accent color. An environment may override those fields and add a
short label, indicator color, icon, and optional banner. For example, a tenant
could retain its logo across Development, Staging, and Production while Production
has a persistent labeled indicator and an operator-defined notice. Environment
names remain arbitrary; do not infer operational policy from names or colors.

Show destination identity in the shell header, compact navigation, and browser
title. Keep the environment label visible on narrow screens and collapsed
navigation. Use text and an icon alongside color; validate readable contrast in
both light and dark mode. Branding must not reuse status colors in a way that
changes the meaning of resource health or operation results. Light/dark/system
color scheme remains a user preference within the administrator-owned theme.
Users do not select or edit themes; administrators configure branding and both
color schemes. System follows the operating system scheme.

Branding is presentation metadata associated with stable tenant/environment IDs,
not an authorization boundary or a resource template attribute. Tenant defaults
belong to tenant administration; environment overrides belong to environment
administration. Initially, trusted host/catalog configuration can provide this
metadata without inventing a central tenant service. Later persisted editing
must use explicit domain management contracts, permissions, and audit records;
ordinary user preference writes must not change branding for everyone.

The WebUI consumes a resolved presentation snapshot for the destination actually
bound to its managers. Change branding only when an environment switch commits,
alongside destination-bound page state. A failed or cancelled switch retains the
current identity; a failed connection must never show another destination's
branding over the old inventory. Scope caches and asset references by stable
identity, and ignore late responses from the previous destination.

### Theme customization contract

Branding includes general theme customization, not only a name and logo. Provide
three complementary authoring levels:

- Common settings: logo, accent, top-bar background and foreground, navigation
  background and foreground, page/surface colors, and environment indicators.
  Administrators should not need CSS for these changes.
- Documented semantic theme tokens: a stable set of CSS custom properties for
  colors, typography, spacing, and corner radii. Map common settings into these
  tokens, and bridge the appropriate values into Fluent UI design tokens so
  controls and shell surfaces remain consistent.
- Optional custom stylesheets: an advanced extension point for tenant and
  environment style overrides beyond the supported settings. Publish stable
  shell styling hooks; selectors targeting undocumented internal markup have
  no compatibility guarantee.

The existing shell already uses `--cloudshell-*` properties. Audit those before
publishing a supported subset; existing internal variables are not automatically
public contracts. Add dedicated top-bar tokens so changing its color does not
require overriding a general surface color or targeting a component's internals.
Support light and dark values for settings/tokens while retaining the user's
light/dark/system selection. Define how extension views consume the same theme.

Resolve typed settings and token values field by field from defaults through
tenant and environment. Apply the resolved theme after built-in styles, followed
by tenant custom CSS and then environment custom CSS in documented cascade layers.
This ordering does not promise that arbitrary selectors or `!important` rules
will obey field-level inheritance. Allow an environment to opt out of inherited
custom CSS without discarding inherited structured settings. Remove previous
styles on destination switching, including portal/dialog surfaces, and never
mutate a process-wide theme for a user's selected environment.

Initially accept custom stylesheets as trusted, host-approved assets. Arbitrary
CSS can hide controls or load external resources; tenant-editable CSS needs an
explicit trust and asset-serving policy, rather than a claim that selector
prefixing makes it safe. Keep HTML and JavaScript out of the theme contract.
Define permitted asset sources, content types, size limits, and image fallback
behavior before adding uploads. Provide an administrator recovery path that
loads the default theme if custom styles make the UI unusable. Preview changes
in light/dark mode and on narrow screens before publishing them.

Account pages may show tenant branding only when the tenant is already established
by a trusted host/route context; otherwise retain neutral CloudShell branding
before sign-in. Custom CSS on account pages requires explicit host opt-in.

Implementation slices:

1. Typed branding configuration, field-by-field resolution, validation, and
   single-environment host support with tests for inheritance/reset behavior.
2. Shared shell projection for logo, semantic theme tokens (including top-bar
   colors), environment indicator, banner, title, and optional custom stylesheets; verify light/dark, keyboard access, narrow screens, and missing assets.
3. Bind tenant defaults and environment overrides to the authorized catalog and
   atomic switching flow once that flow exists. Test concurrent users/tabs,
   failed switches, and identical resource IDs across destinations.
4. Add authorized administration with an effective preview and clear inherited
   values. Define persistence, API/client projection, asset lifecycle, and
   equivalent launcher configuration before claiming surface parity.

Branding does not itself enforce read-only mode or stronger production-operation
confirmation. Those remain explicit operational policies.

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

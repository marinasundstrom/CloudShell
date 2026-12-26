# Tenant environments

## Status

- Status: Partially implemented; routed environment selection is available.
- Strategy fit: High; a business can manage several environments with independent Control Planes.
- Canonical current behavior: [Hosting](../../hosting-model.md), [authentication](../../authentication-and-authorization.md), [persistence](../../persistence.md), and [resource metadata](../../resource-metadata.md).
- Remaining action: verify destination session expiry and browser history navigation.
- Out of scope: multiple environments inside one Control Plane, multi-tenant Control Planes, automatic Control Plane provisioning, billing, and cross-environment resource sharing.

## Tenant ownership at signup

See [tenant ownership](../../administration.md#tenant-ownership) for local
signup and [ownership changes](../../administration.md#ownership-changes)
for transfer and recovery. [External signup](../../installation.md#signup-with-openid-connect)
pins the original issuer and subject. The same
[ownership workflow](../../administration.md#ownership-changes) supports fresh
provider authentication. [External owner recovery](../../administration.md#recover-an-external-owner-account)
preserves the original login link. [Linked sign-in methods](../../administration.md#linked-sign-in-methods)
support one additional OIDC provider. [Account migration](../../administration.md#provider-migration)
can replace a user's original login. [Enrollment switch and retirement](../../installation.md#switch-enrollment-and-retire-the-original-provider)
move invitation redemption first and require every existing account to migrate.
An email match or first login to an existing tenant must never confer ownership.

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
inheritance, theme changes on switching and persisted administration remain proposed.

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
   [switching flow](../../hosting-model.md#environment-selection). Test concurrent users/tabs,
   failed switches, and identical resource IDs across destinations.
4. Add authorized administration with an effective preview and clear inherited
   values. Define persistence, API/client projection, asset lifecycle, and
   equivalent launcher configuration before claiming surface parity.

Branding does not itself enforce read-only mode or stronger production-operation
confirmation. Those remain explicit operational policies.

## Identity and access

See [configured membership and external providers](../../authentication-and-authorization.md#tenant-membership-and-environment-admission)
and [scoped client access](../../hosting-model.md#destination-bound-clients).
See [live Keycloak delegation](../../authentication-and-authorization.md#live-keycloak-delegation)
for concurrent HTTP sessions and identical resource IDs.
Decide how administrators invite users, update membership and revoke active
sessions without restarting hosts. Keep email separate from immutable identity.

## Current implementation audit

| Surface | Current behavior | Required change |
| --- | --- | --- |
| Heading | [Routed shells offer authorized choices](../../hosting-model.md#environment-selection) | Verify tenant branding across origins |
| Remote DI | [Origin binding](../../hosting-model.md#environment-bound-shell-routes) selects a scoped bundle after access checks | Audit custom provider clients and caches |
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

[Environment selection](../../hosting-model.md#environment-selection) uses the
[shared guard](../../hosting-model.md#unsaved-navigation-protection).
Review future custom editors and provider subscriptions against this contract.
[Shell ticket revocation](../../authentication-and-authorization.md#delegated-session-revocation)
covers several tabs and a pending dialog. External logout notifications remain open.

## Implementation slices and acceptance checks

The catalog and client-bundle contract are implemented and documented in
[Hosting](../../hosting-model.md#destination-bound-clients). Tests cover concurrent
destinations/callers, in-flight operations, denied and cancelled connection creation,
shared transport disposal, scopes, redirects, and cookies. Configured tenant
admission and guarded selection are available.

[Routed reconnects](../../hosting-model.md#routed-circuit-reconnects) recheck
the original login and destination.

1. Use [routed provider isolation](../../hosting-model.md#routed-provider-views)
   for each new adapter and test cancellation of custom caches and open streams.
2. Extend browser coverage to Back/Forward, expired destination sessions and
   permission changes while the menu is open.
3. Provider views, settings, palettes, telemetry, notifications, and runtime audit.
   Verify each view reaches the selected Control Plane; check shared-machine
   container/process ownership and recovery without duplicate adoption.

Keep unsupported remote provider views explicit.
Move completed contracts to feature documentation as implementation lands.

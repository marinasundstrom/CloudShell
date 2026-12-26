# Changelog

This is the dated CloudShell change history. It records implementation slices,
stabilization work, samples, and documentation changes after they land.

Use [ADR](ADR.md) for architectural and product decisions,
[Roadmap](docs/roadmap.md) for milestone scope and task order, and
[CloudShell goal](docs/goal.md) for the durable product goal. Changelog entries
link to ADR entries when a change depends on a recorded decision.

## Changes

- Show [desired and serving revisions](docs/resource-templates.md#deployment-revisions)
  after template apply, on the container app deployment page and in CLI
  resource details, including after staged Docker rollback
  ([ADR-20261226-044](ADR.md#adr-20261226-044-observe-serving-revisions-at-the-runtime)).

- Read staged Docker routes and replica slots from the same
  [scoped state directory](docs/resource-storage.md) used for publication.

- Preview scoped template deployments in Resource Manager and the CLI,
  with optional stale review detection on apply
  ([ADR-20261226-043](ADR.md#adr-20261226-043-preview-through-the-destination-graph-planner)).

- Show the active enrollment issuer and remaining migration count in
  [Tenant console](docs/administration.md#provider-migration). Verify
  sign-in, invitations and owner verification after removing the original
  realm from a disposable Keycloak server.

- Support [switching tenant enrollment and retiring the original OIDC provider](docs/installation.md#switch-enrollment-and-retire-the-original-provider)
  with persistent issuer checks and a guard against stranding users
  ([ADR-20261226-042](ADR.md#adr-20261226-042-switch-enrollment-before-retiring-tenant-sign-in)).

- Expose [provider migration](docs/installation.md#enable-provider-migration)
  in Quick settings and exercise owner and Reader migration between live
  Keycloak realms, including recovery and transfer verification.

- Add [per-account OIDC migration](docs/administration.md#provider-migration)
  preserving tenant ownership, user identifiers and existing grants
  ([ADR-20261226-041](ADR.md#adr-20261226-041-migrate-a-tenant-login-without-replacing-its-user)).

- Add opt-in [secondary OIDC sign-in](docs/installation.md#enable-an-additional-sign-in-provider)
  with self-service linking and removal in Quick settings and two-realm Keycloak coverage.

- Add [linked sign-in methods](docs/administration.md#linked-sign-in-methods)
  to local and external tenant accounts with session-bound review and revocation
  ([ADR-20261226-040](ADR.md#adr-20261226-040-keep-the-original-tenant-sign-in-method-authoritative)).

- Connect [tenant owner recovery](docs/administration.md#recover-an-external-owner-account)
  to the provider sign-in page and exercise Keycloak's required password
  change after ownership transfer.

- Add [external owner recovery](docs/administration.md#ownership-changes)
  with current-owner checks, replay protection and session invalidation
  ([ADR-20261226-039](ADR.md#adr-20261226-039-keep-external-owner-credential-recovery-at-the-provider)).

- Add [ownership transfer through OpenID Connect](docs/administration.md#ownership-changes)
  to the Tenant console and extend the Keycloak browser test to cover the handoff.

- Require fresh, session-bound provider authentication for external tenant
  ownership changes and invalidate both memberships on transfer
  ([ADR-20261226-038](ADR.md#adr-20261226-038-require-fresh-provider-authentication-for-ownership-transfer)).

- Add [OpenID Connect tenant signup and member sign-in](docs/installation.md#signup-with-openid-connect)
  to the combined host, including invitation redemption without local passwords.

- Bind [external tenant owners and invited members](docs/administration.md#external-tenant-membership)
  to a pinned issuer and subject through passwordless Identity accounts
  ([ADR-20261226-037](ADR.md#adr-20261226-037-bind-external-tenant-membership-to-issuer-and-subject)).

- Add [Manage ownership](docs/administration.md#ownership-changes) to the
  tenant console and an owner recovery form to local signup hosts.

- Add audited [tenant ownership transfer and single-use recovery](docs/administration.md#ownership-changes)
  with versioned admission for both accounts
  ([ADR-20261226-036](ADR.md#adr-20261226-036-keep-signup-ownership-in-versioned-local-membership)).

- Add [self-service signup](docs/installation.md#self-service-tenant-signup)
  to fresh combined hosts with email verification, explicit opt-in and
  automatic handoff to the normal portal.

- Provision the first verified [tenant owner](docs/administration.md#tenant-ownership)
  through an opt-in host workflow with single-use verification and pinned recovery
  ([ADR-20261226-035](ADR.md#adr-20261226-035-bind-tenant-ownership-to-verified-signup-on-a-fresh-host)).

- Open tenant membership in the main portal and provide a separate
  [service view](docs/administration.md#multiple-control-planes) for reviewing
  users and usage and confirming invitation changes per destination.

- Add a [delegated service directory](docs/administration.md#multiple-control-planes)
  across independent Control Planes without opening resource workspaces.

- Require a validated bearer and pinned caller context for
  [service directory reports and enrollment changes](docs/control-plane-api.md#remote-service-administration)
  ([ADR-20261226-034](ADR.md#adr-20261226-034-separate-the-service-directory-from-workspace-connections)).

- Show [environment usage summaries](docs/administration.md#usage) in both
  administration consoles without granting access to individual resources.

- Let service administrators [pause or resume tenant invitations](docs/administration.md#tenant-settings)
  without changing existing memberships or workloads.

- Manage invited [tenant users](docs/administration.md#manage-users-in-tenant-console)
  in Tenant console, including role changes, suspension and restoration.

- Add separate [service and tenant consoles](docs/administration.md#open-a-console)
  with scoped directory search, account support and local invitation acceptance.

- Separate service directory and tenant permissions. Add membership discovery,
  audited local invitations and durable environment admission
  ([ADR-20261226-033](ADR.md#adr-20261226-033-separate-service-inspection-and-tenant-membership-administration)).

- Allow local servers to validate Blob Storage UI services without an environment
  router. A routed connection remains unavailable without its binding.

- Add [read-only help desk lookup](docs/authentication-and-authorization.md#help-desk-account-inspection)
  for a single local account, with environment membership checks and audit events.

- Report [administration capabilities](docs/control-plane-api.md#administration-discovery)
  from the active Control Plane for combined and remote clients
  ([ADR-20261226-032](ADR.md#adr-20261226-032-discover-administration-capabilities-at-their-owner)).

- Guide server administrators through [first-time setup](docs/installation.md#guided-setup)
  with a loopback browser wizard, one-time code and optional CLI sign-in.

- Provision and restore a [first environment and administrator](docs/installation.md)
  with resumable host-owned setup
  ([ADR-20261226-031](ADR.md#adr-20261226-031-pin-the-first-environment-before-initializing-state)).

- Fix server startup when [host-run applications](docs/hosting-model.md)
  are disabled. Resource Manager now skips their endpoint and view registrations.

- Add [interactive CLI login, whoami and logout](docs/cli.md#interactive-sign-in)
  with OS credential storage and explicit renewal
  ([ADR-20261226-030](ADR.md#adr-20261226-030-keep-interactive-credentials-in-the-os-store)).

- Add opt-in [CLI device authorization](docs/authentication-and-authorization.md#cli-device-authorization)
  and admitted caller inspection ([ADR-20261226-029](ADR.md#adr-20261226-029-approve-cli-sessions-in-a-browser)).

- Select [named CLI contexts](docs/cli.md#installation-contexts) for resource
  operations, template deployment and lifecycle administration.

- Add [verified installation connections](connections.md#net-client) to the
  Control Plane SDK with fresh discovery and identity checks on reconnect.

- Discover authorized [installation environments](docs/connections.md)
  and check expected contexts at the destination
  ([ADR-20261226-028](ADR.md#adr-20261226-028-verify-installation-contexts-at-each-destination)).

- Show the initiator fingerprint and audit event in Resource Manager's
  [preparation history](docs/resource-storage.md#review-and-retry).

- Show the initiator fingerprint and audit event for each manual retry in
  [CLI lifecycle history](docs/cli.md#lifecycle-events).

- Attribute manual preparation retries to the destination audit actor and
  event ([ADR-20261226-027](ADR.md#adr-20261226-027-attribute-manual-retries-at-the-destination)).
  Rerun [lifecycle.sql](eng/sql/lifecycle.sql) before upgrading SQL Server hosts.

- Show [preparation diagnostics and history](docs/resource-storage.md#review-and-retry)
  in Resource Manager settings, including earlier failures after recovery.

- Show the latest preparation result and earlier retry diagnostics with
  [`cloudshell lifecycle list --history`](docs/cli.md#lifecycle-events).

- Record [preparation attempts](docs/resource-storage.md#preparation-history)
  for creation, retries and recurring checks in SQLite and SQL Server.
  Existing shared deployments must rerun the schema script and grant access
  to the attempts table ([ADR-20261226-026](ADR.md#adr-20261226-026-journal-each-preparation-invocation)).

- Add [lifecycle review and confirmed retries](docs/resource-storage.md#review-and-retry)
  to Resource Manager settings.

- List and retry incomplete tenant and environment creation events from
  the [CloudShell CLI](docs/cli.md#lifecycle-events).

- Add scoped [lifecycle inspection and retry](docs/control-plane-api.md#lifecycle-administration)
  with an isolated recovery host ([ADR-20261226-025](ADR.md#adr-20261226-025-recover-existing-creation-events-through-the-destination)).

- Verify [distributed lifecycle recovery](docs/resource-storage.md#verify-shared-coordination)
  across independent hosts against live SQL Server.

- Coordinate tenant and environment creation across Control Plane hosts
  with [SQL Server](docs/resource-storage.md#shared-coordination)
  ([ADR-20261226-024](ADR.md#adr-20261226-024-coordinate-assignment-creation-through-sql-server)).

- Exercise ordered creation scripts and recurring preparation across
  [three live SMB mounts](docs/resource-storage.md#live-smb-verification).

- Support [local tenant and environment creation](docs/hosting-model.md#local-tenant-and-environment-creation)
  from the combined host or a custom administrative host before server startup.

- Add [tenant and environment creation scripts](docs/resource-storage.md#creation-events)
  with durable retries and separate every-start hooks
  ([ADR-20261226-023](ADR.md#adr-20261226-023-register-tenant-and-environment-creation-durably)).

- Verify [SMB isolation](docs/resource-storage.md#live-smb-verification)
  with three credentials, scripted preparation and managed blob restarts.

- Run optional [tenant and environment preparation scripts](docs/resource-storage.md#administrator-preparation)
  before storage allocation ([ADR-20261226-022](ADR.md#adr-20261226-022-prepare-configured-assignments-at-host-startup)).

- Check private [storage assignments](docs/resource-storage.md#private-mounts)
  and optionally pin mounted roots across active managed blob requests
  ([ADR-20261226-021](ADR.md#adr-20261226-021-fail-closed-on-unsafe-storage-assignments)).

- Use [assigned storage](docs/resource-storage.md#provider-placement) for
  generated Compose and Traefik files, combined-host preferences and dashboards.

- Store [blob object versions](docs/resources/blob-storage.md#operating-the-store)
  in assigned file storage while retaining reads of existing inline SQLite data.

- Route [provider runtime files and volumes](docs/resource-storage.md#provider-placement)
  through the destination's storage allocator and keep managed paths out of volume metrics.

- Assign [Control Plane storage](docs/resource-storage.md) by tenant,
  environment and authenticated user, with separate roots for state and files.

- Bind [managed blob transfers](docs/resources/blob-storage.md#resource-manager)
  to the active routed environment and verify two live HTTPS destinations.

- Provision [managed Blob Storage](docs/resources/blob-storage.md#managed-provisioning)
  from the resource graph and generate per-workload credentials at startup.

- Register [blob containers in Resource Manager](docs/resources/blob-storage.md#resource-manager)
  and browse, upload, download and conditionally delete objects through trusted connections.

- Add [CLI blob transfers](docs/resources/blob-storage.md#cli) with explicit
  service credentials, conditional uploads and non-overwriting downloads.

- Add [blob container builders](docs/resources/blob-storage.md#launchers)
  to the C#, Go, Java, Python and TypeScript launcher workflows.

- Register [blob containers](docs/resources/blob-storage.md#resource-model)
  through the storage resource model and discover endpoints from referenced apps.

- Add a [Blob Storage .NET client](docs/resources/blob-storage.md#net-client)
  for streaming uploads and downloads, listing and conditional updates.

- Add [Blob Storage](docs/resources/blob-storage.md) with local persistence,
  scoped access, paginated listing, ranged downloads and conditional writes.
  See [ADR-20261226-015](ADR.md#adr-20261226-015-serve-blob-content-through-a-dedicated-cloudshell-api).

- Verify [Resource Manager traffic switching and automatic rollback](docs/resource-templates.md#live-docker-verification)
  through Keycloak and Chromium, including the Health page after recovery.

- Verify [CLI traffic switching and automatic rollback](docs/resource-templates.md#live-docker-verification)
  with two live replicas, one failed candidate and a failed public route.

- Stage local Docker HTTP replacements, confirm traffic switching and
  roll back failed readiness or ingress checks.
  See [ADR-20261226-014](ADR.md#adr-20261226-014-stage-docker-http-replicas-behind-the-existing-ingress).

- Verify [Resource Manager container rollouts](docs/resource-templates.md#live-docker-verification)
  in Chromium with Keycloak, live scope changes, Docker and the Health page.

- Verify [CLI container rollouts](docs/resource-templates.md#live-docker-verification)
  with cold Docker pulls, scoped denials, retry and version-specific HTTP health checks.

- Use the selected Control Plane schema for [Resource Manager template imports](docs/resource-templates.md#scoped-template-deployment)
  and verify scoped apply with Chromium and Keycloak.

- Verify [scoped CLI deployments](docs/cli.md#apply-resource-templates) against
  a running CloudShell destination and return failure for uncommitted applies.

- Authorize [scoped template deployment](docs/resource-templates.md#scoped-template-deployment)
  before graph changes ([ADR-20261226-013](ADR.md#adr-20261226-013-authorize-the-complete-deployment-before-graph-commit)).

- Add [operator assignment review](docs/authentication-and-authorization.md#operator-assignment-review)
  to Resource Management settings with individual confirmation and refresh.

- Review and revoke [orphaned operator assignments](docs/authentication-and-authorization.md#operator-assignment-review)
  through the destination and remote client ([ADR-20261226-012](ADR.md#adr-20261226-012-review-operator-grants-in-their-original-scope)).

- Verify destination administration changes and revoked settings writes
  with [live Keycloak delegation](docs/authentication-and-authorization.md#live-keycloak-delegation).

- Protect shared orchestration changes and unscoped identity provider
  setup with `control-plane.configure`. Preserve resource-specific setup
  permissions for providers with a provisioning resource.

- Require both administration permissions to toggle [shared Control Plane
  extensions and dependencies](docs/extensions.md#activation-authority).

- Check the signed-in UI principal and live role mappings for standalone
  shell administration, including organization dashboard publishing.

- Require `identity.users.manage` for built-in user administration and offer
  separate shell and Control Plane roles on the Users page.

- Separate [shell and Control Plane administration](docs/authentication-and-authorization.md#administration-boundaries).
  Default container host settings and shared tag colors now use destination
  permissions ([ADR-20261226-011](ADR.md#adr-20261226-011-separate-ui-host-administration-from-destination-configuration)).

- Show [resource group operator controls](docs/authentication-and-authorization.md#group-operator-access)
  and distinguish group and direct sources in My access.

- Expose [group operator administration](docs/control-plane-api.md#change-operator-access)
  through the Control Plane API and remote client.

- Apply [group operator grants](docs/authentication-and-authorization.md#group-operator-access)
  to current registered members and preserve independent direct assignments
  ([ADR-20261226-010](ADR.md#adr-20261226-010-evaluate-operator-grants-against-current-resource-group-membership)).

- Disable operator assignments when their configured storage path is under the web root.

- Add confirmed [operator grant and revoke controls](docs/authentication-and-authorization.md#operator-access)
  to My access on resource overview and access control pages.

- Expose [operator access changes](docs/control-plane-api.md#change-operator-access)
  through the private destination API and remote resource manager.

- Add scoped [operator assignments](docs/authentication-and-authorization.md#operator-access)
  with destination persistence, live checks and private audit records
  ([ADR-20261226-009](ADR.md#adr-20261226-009-separate-operator-assignments-from-workload-permissions)).

- [Audit destination role mapping changes](docs/authentication-and-authorization.md#access-auditing)
  on configuration reload, ignoring duplicate and reordered values.

- [Audit permission grants and revocations](docs/authentication-and-authorization.md#access-auditing)
  with separate outcomes for applied changes and idempotent retries.

- Record [principal inspections](docs/authentication-and-authorization.md#access-auditing)
  in a private Control Plane audit sink ([ADR-20261226-008](ADR.md#adr-20261226-008-keep-access-audits-private-to-the-destination)).

- Show [Inspect another principal](docs/authentication-and-authorization.md#scoped-principal-inspection)
  beneath My access for authorized inspectors. Exercise exact lookup and
  revocation during a live Keycloak session in Chromium.

- Add [scoped principal inspection](docs/control-plane-api.md#inspect-a-directory-principal)
  to the remote manager and HTTP API. Verify local Identity users, private
  responses and indistinguishable denied and missing lookups.

- Authorize [directory access inspection](docs/authentication-and-authorization.md#scoped-principal-inspection)
  within a resource or group, with an Identity resolver and external extension
  point ([ADR-20261226-007](ADR.md#adr-20261226-007-separate-scoped-directory-inspection-from-self-access)).

- Show [My access](docs/authentication-and-authorization.md#effective-resource-access)
  on resource Overview and Access control. Verify scoped results and refresh
  after revocation and restoration with live Keycloak and Chromium.

- Serve [caller-scoped access reports](docs/control-plane-api.md#effective-access)
  through the Control Plane API and remote resource manager.

- Explain [effective resource access](docs/authentication-and-authorization.md#effective-resource-access)
  with the destination's matching permissions and scopes
  ([ADR-20261226-006](ADR.md#adr-20261226-006-explain-resource-access-at-the-destination)).

- Add [container app scaling rules](docs/resources/container-apps.md#demand-based-scaling) for HTTP concurrency and provider-reported backlog, including RabbitMQ activation from zero on local Docker ([ADR-20261226-005](ADR.md#adr-20261226-005-keep-activation-outside-container-app-replicas)).
- Restore armed HTTP and RabbitMQ triggers automatically after a Control Plane restart on the same host. Explicitly stopped apps stay stopped.

- Verify [destination role changes](docs/authentication-and-authorization.md#destination-role-changes)
  with the same Keycloak login across API calls, remote managers, an idle
  log stream and the connected Chromium inventory.

- Retire [log sessions](docs/observability.md#log-session-authorization)
  on destination role mapping changes and require fresh admission after
  restoration ([ADR-20261226-004](ADR.md#adr-20261226-004-retire-log-sessions-when-mapped-grants-change)).

- Apply [destination role changes](docs/authentication-and-authorization.md#destination-role-changes)
  to subsequent permission checks within the same login
  ([ADR-20261226-003](ADR.md#adr-20261226-003-evaluate-destination-role-mappings-on-configuration-reload)).

- Verify [session revocation](docs/authentication-and-authorization.md#delegated-session-revocation)
  across connected tabs, a pending switch and concurrent Control Plane log
  streams with Keycloak and Chromium.

- Stop [delegated log streams](docs/hosting-model.md#delegated-log-streams)
  when the login or environment connection ends, including blocked reads
  and paused consumers ([ADR-20261226-002](ADR.md#adr-20261226-002-bind-remote-log-streams-to-the-admitted-login)).

- Add an [environment menu](docs/hosting-model.md#environment-selection) for users
  admitted to multiple environments. Verify denied switches, unsaved edits,
  keyboard navigation and a narrow dark viewport with live Keycloak and Chromium.

- Add the [Blink sample](samples/Blink/README.md) with MQTT device commands, Raven contracts, a shared web and mobile operator panel, and a private development tunnel.

- Verify [environment choices](docs/hosting-model.md#environment-selection) against destination
  membership and retire the original binding on approved departure
  ([ADR-20261226-001](ADR.md#adr-20261226-001-switch-environments-by-ending-the-admitted-circuit)).

- Protect [unsaved edits](docs/hosting-model.md#unsaved-navigation-protection)
  when creating resource groups and local users, assigning access and changing
  Resource Manager settings. Verify grant failure and retry, and exercise Escape
  and discard in a signed-in browser.

- Keep unsaved [resource configuration](docs/hosting-model.md#unsaved-navigation-protection)
  after rejected updates and concurrent edits. Restrict certificate catalogs and
  local registration procedures in [routed editors](docs/hosting-model.md#routed-provider-views).

- Guard creation wizards and offer explicit [draft retention](docs/hosting-model.md#registration-drafts)
  within one authorized circuit. Test route and draft ID isolation, single use and
  invalidation. Cover Stay, restore and discard in Chromium
  ([ADR-20261215-006](ADR.md#adr-20261215-006-keep-registration-drafts-within-one-authorized-circuit)).

- Isolate [provider runtime views](docs/hosting-model.md#routed-provider-views)
  from UI-host services and signal cancellation when admission ends. Verify
  separate stream markers with live Keycloak and reject accidental local reads
  ([ADR-20261215-005](ADR.md#adr-20261215-005-require-explicit-runtime-adapters-for-routed-views)).

- Revalidate [routed circuits on reconnect](docs/hosting-model.md#routed-circuit-reconnects)
  and preserve the provider view for the same active sign-in after fresh
  admission. See [ADR-20261215-004](ADR.md#adr-20261215-004-revalidate-retained-circuits-on-transport-reconnect).

- Verified [routed provider views](docs/hosting-model.md#routed-provider-views)
  against independent container apps and SQL databases with matching IDs.
  Routed Event Broker panels decline direct reads with anonymous or host
  credentials. RabbitMQ panels flag missing provider support explicitly.

- Added [environment-bound shell routes](docs/hosting-model.md#environment-bound-shell-routes)
  to split hosting. Page rendering and scoped managers require matching
  destination admission. See [ADR-20261215-003](ADR.md#adr-20261215-003-bind-a-split-shell-origin-to-one-authorized-destination).

- Bound Keycloak delegation to [server-side sign-in sessions](docs/hosting-model.md#server-side-sign-in-sessions)
  so interactive callers can exchange tokens after the HTTP request ends.
  Logout, replacement and expiry invalidate the original login.

- Verified simultaneous Keycloak sign-ins with opposite environment grants
  and identical resource IDs on two independent Control Planes.

- Added a [Keycloak delegation sample and live sign-in check](samples/SplitHosting/README.md#keycloak-delegation-check)
  covering OIDC login, per-environment token exchange, destination membership
  and wrong-audience rejection.

- Added [delegated Blazor connections](docs/hosting-model.md#delegated-webui-connections)
  with per-destination token acquisition and invalidation on user changes.

- Added opt-in [tenant admission](docs/authentication-and-authorization.md#tenant-membership-and-environment-admission)
  for scoped environment connections, Control Plane management APIs and
  in-process permission checks. External schemes can supply a stable directory
  identity. See [ADR-20261215-002](ADR.md#adr-20261215-002-enforce-tenant-admission-at-the-destination).

- Prioritized [team environments](docs/roadmap.md#team-environments) across
  tenancy, access management, direct UI and CLI deployments, terminals and AI.
  Tracked Launcher compatibility alongside those features.

- Added a Get started guide to resource navigation and Compact and Comfortable spacing on desktop, tablet and phone.

- Added SQL Server to the website workspace tour and widened all three desktop captures to show the full row of resource panels.

- Refreshed five website screenshots from running samples and documented the capture settings for future updates.

- Made the Resources workspace the first website tour view. Switch between API and Frontend dashboards to see how the compact list keeps other resources in reach.

- Illustrated infrastructure as code with equivalent YAML and C# declarations, and documented the UI refresh and Control Plane fixes in Preview 6.

- Added Preview 6 release notes, upgrade guidance and NuGet.org installation instructions to the website and sample documentation.

- Enabled direct NuGet.org previews with verified GHCR image reuse, package availability checks and a live CLI smoke test.

- Updated the Application Topology smoke test for name mappings, capability and operation counts, deferred environment loading, deployment records and the health summary.

- Disabled configuration file watching in client contract and authentication tests that use fixed in-memory settings.

- Fixed repeat builds of the SignalR Container App host by excluding generated files from nested projects.

- Enabled optional Dev Tunnels in the JavaScript Container App sample. Starting the sample leaves the frontend local until you configure a tunnel.

- Resource actions use an operation-owned service scope so reloading the WebUI
  during dependency startup does not dispose services still needed by the action.
  Authorization, cancellation, and resource-change notifications are preserved
  ([ADR-20261203-007](ADR.md#adr-20261203-007-keep-resource-action-services-alive-for-the-operation)).

- Fixed standalone CLI packaging on clean checkouts and added a package workflow check for the bundled host restore.

- Show CLI usage for -h and --help after commands and arguments, while preserving help as a positional resource ID.

- Use stable .NET 11 packages for persistence, identity, configuration and dependency injection. Restore EF tooling alongside DocFX and record the running EF version when baselining older databases.

- Showed the shared RabbitMQ broker and volume in the homepage tour and refreshed the Java, RabbitMQ and SQL Server guide images from running samples.

- Updated all four homepage screenshots and the .NET trace and container replica guides using the Application Topology and SignalR samples.

- Increased the default gap between two connected resource cards so the dependency label stays readable.

- Replaced the landing page diagram and carousel with a keyboard-accessible tour of a fallback trace, replicas, dependencies and inventory.

- Generate the SignalR frontend index in its host and serve runtime assets through the static asset manifest. Check that the generated startup script returns JavaScript.

- Preserve the stderr stream for dotnet watch startup hints without marking hot reload and restart instructions as errors.

- Disable shared build servers and drain both output streams independently when publishing the Project Reference API for its executable startup test.

- Use stable .NET 11 SDK and ASP.NET runtime base images for the configuration store, secrets vault and device registry.

- Move build and package verification to .NET SDK 11.0.101 and update ASP.NET Core, OpenAPI, cryptography and SQL client dependencies to resolve NuGet audit warnings.

- Stop watched .NET projects on Unix without leaving the watcher and application listening after the launcher exits.

- Run both registry checks without a silent Compose skip and stop pulling unused SQL Server and Keycloak images for registry CI.

- Check the identity registration wizard and provisioning target in the Keycloak smoke tests, and preserve other Compose projects during cleanup.

- Prevent package verification from failing with a broken pipe when checking the CLI archive for its README.

- Let Docker manage and remove smoke registry storage so root-owned uploads cannot prevent Linux test cleanup. Keep the sample directory as the default for local runs.

- Withdraw development tunnel observations and dispose provisioned sessions even if the host stops before the background worker starts.

- Fix Windows cleanup in the redirected volume test while keeping the assertion that provisioning leaves the target untouched.

- Exclude local sample Data directories from Git and check for tracked runtime data during cross-platform verification.

- Report failed Docker lifecycle commands, keep failed inspections distinct from missing containers, and verify pause and resume with the live registry.

- Preserve uploaded blobs in the Container App Deployment sample across managed registry restarts. Smoke tests now verify the downloaded bytes after container recreation and leave existing registries and volumes alone.

- Show Starting during local SQL Server startup and restart, including readiness checks, and Stopping during shutdown. Reject concurrent lifecycle commands for the same server and clear transient state on failure.

- Verify the Application Topology frontend can reach its API and database both after explicit service starts and after a single start request with automatic dependencies.

- Give Container Host and Application Topology smoke runs unique SQL Server containers and data directories. Check the actual writable Docker mount and preserve existing development containers during readiness and shutdown tests.

- Run sample smoke hosts with temporary SQLite databases, hosts files and Traefik output directories so tests preserve developer data and certificates.

- Return read status and metadata from the example API vault routes. Verify direct and service-discovery reads, missing keys and unavailable vaults without exposing secret values or falling back to arbitrary application settings.

- Restore Resource Host sign-in and permission smoke coverage after the login color scheme selector rename.

- Suppress the empty metrics prompt when the Metrics explorer displays live monitoring snapshots from a resource or its replicas.

- Verify CPU and process metrics for each SignalR Docker replica through the monitoring API and check the metrics loading state during server rendering.

- Wait for a replicated Docker app’s published route to pass declared HTTP startup or readiness checks, falling back to health checks, before reporting startup complete.

- Prevent background replica repair from recreating containers while a workload is stopping.

- Show telemetry from scoped runtime producers in app dashboards and explorers when direct resource queries return no data.

- Show short startup progress messages for preparation, replicas and routing while retaining detailed events and diagnostics.

- Restore All logs and recent dashboard logs for container apps with live replica log sources.

- Stop unrelated sample smoke tests from deleting live replicated API, SignalR
  and RabbitMQ containers. Load balancer readiness checks remove only their own
  temporary hosts file.

- Show full node names and available detail links on tap in the resource graph and environment map, with arrow-key navigation and Escape to dismiss.

- Center the full resource graph on the exact resource linked from a dashboard, and keep the system dashboard link at overview scale.

- Separate arrows on dashboard relationship cards, preserve identifying name suffixes, and show a line sample for each visible relationship type.

- Restore resource graph and environment map searches and selected matches on browser Back and Forward.

- Fit resource graph and environment map labels to their cards while keeping identifying suffixes, and omit lifecycle dots for unreported states and inferred host networks.

- Distinguish long endpoint routes in the resource inventory, page addresses in pairs, and give phone users wider rows and separate forwarding link targets.

- Keep inventory refinements when returning from a resource, simplify expanded list navigation, and offer Clear filters beside multiple active filters.

- Link system dashboard lifecycle counts to filtered resource lists, distinguish resources without lifecycle state, and improve phone inventory controls.

- Make the full relationship row tappable on both dashboards, respect phone density, and show pending lifecycle actions in the resource diagram.

- Keep resource names and status indicators inside a single full-size relationship diagram link across touch and desktop layouts.

- Link Event Broker dashboard readings to the exact latest stream and streams sorted by retained count. Distinguish missing timestamps from empty streams.

- Link SQL Server state and Device Registry presence counts to filtered inventories with a reusable responsive summary link.

- Link container capacity warnings to affected slots, including failed repairs on running replicas, and support overlapping inventory filters for UI extensions.

- Add search, state filters and paging to large container replica lists in Scale and replicas and Monitoring while preserving application totals and draft edits.

- Share linked RabbitMQ queue depth rows across the dashboard and Broker status, distinguish missing counts from zero and fit throughput charts to narrow panels.

- Compact the RabbitMQ dashboard charts, distinguish missing rates from zero, and link queue depth rows to filtered Broker status.

- Allow slow dashboard signal and RabbitMQ reads to finish across polls and share PanelRefresh with extension authors.

- Page recent logs, activity and traces in groups of three to keep complete dashboard entries visible during refreshes.

- Use shared resource rows for Needs attention, separate diagnostic links from lifecycle state, and keep graph paging controls together on narrow dashboards.

- Align resource lifecycle and health details across card widths and shorten dashboard failure previews with touch-friendly links to Activity and Configuration.

- Distinguish same-host dashboard endpoint previews across pages and align paging with endpoint details.

- Preview long endpoint paths in dashboard widgets with inline expansion and full link and copy targets.

- Page through loaded Usage trends in both views and avoid showing flat charts or estimates for a single reading.

- Adapt summary cards to expandable phone rows and apply Compact and Comfortable spacing to workspace and resource panels.

- Open a single failed check when entering resource Health and show affected scopes before probe settings.

- Summarize health check observations by status and show failures first in searchable, paged lists across both Health views.

- Page the Health workspace, collapse healthy resources in larger results, highlight matching checks and wrap long resource names.

- Link dashboard health counts to filtered Health results and show failing check names or totals in Status and Needs attention.

- Find operations, services and span IDs in large waterfalls and share keyboard and match navigation controls with graph search.

- Preserve the trace source, scope and list filters when inspecting spans and restore focus to the opened trace on return.

- Search loaded traces by operation, service or ID, filter for failures and open matching spans from a compact trace list.

- Add local search and severity filters to loaded Logs and Activity, page events and reveal matching text in compact log details.

- Keep long log and activity messages readable in dashboard widgets with a reusable ResourceMessagePreview and a keyboard-accessible full message dialog.

- Link correlated dashboard logs and activity to their spans and open flagged requests at the visible failure in both Recent traces and the Traces pane.

- Preserve span selection from logs and activity, keep resource trace navigation in context, and add accessible shortcuts between stacked waterfall and span details.

- Link Service map and Dependencies paths to the latest failing span and latest call, and let users step through errors in the trace waterfall.

- Page service connections and service cards independently in Telemetry. Rank dependencies by calls, p95 latency or failed calls and isolate paths with errors.

- Find services and follow direct connections across the Service map and Dependencies tabs. Expand compact ranked paths to inspect full names, latency and errors.

- Search the Environment map for resources, services, replicas and routes with the shared graph toolbar. Keep matches in focus across layer changes and reserve room for zoom controls.

- Find resources in dense dependency graphs, step through matches and keep their connections in view as network topology changes.

- Kept resource header tags on one line and made room for toolbar actions alongside long names and on small touch screens.

- Fixed overlapping resource inventory tag previews and adjusted the hidden tag count to the available row width.

- Reduced resource inventory refresh work by batching direct group lookups, skipping capability checks for rows without actions, and merging startup declarations with a single persisted registration read.

- Made resource tags and system labels searchable and paged, wrapped long tag values in the editor, and focused the field when selecting a tag.

- Shared searchable, paged attributes across Device Registry properties and claims, Logs and Traces, and improved narrow detail layouts.

- Updated shared application configuration to show properties before dependency resolution, with searchable startup dependencies, lifecycle indicators and compact troubleshooting details.

- Made RabbitMQ Broker endpoint contracts searchable and copyable, included alternate mappings and AMQPS, and kept loading and retry feedback local to the pane.

- Separated incoming and outgoing resource access in Identity and added responsive, searchable permission tables with paging to Identity and Access control.

- Separate searchable child resources from the Overview dependency graph, share responsive resource links with the SQL Server widget, and hide single-choice filters until needed.

- Preview expandable addresses in the resource inventory and Overview, page the Endpoints widget, and preserve distinct tunnel sources and unresolved ports.

- Group and page resource diagnostics with reusable inventory controls, show errors first, and derive load-balancer protocol counts from complete route inventories.

- Configuration → Endpoints now shows searchable, paged network mappings and load-balancer routes on both the gateway and target, with related resource links and narrow-screen layouts.

- Endpoint configuration now separates mapped addresses from declared endpoints, filters both with ResourceInventoryTable and uses one selected target for application exposure actions.

- DNS zone and Configuration views share a responsive, searchable mapping inventory with status filters, linked resources and mapped addresses.

- Storage and volume status use responsive detail panels and shared consumer data. UI extensions can use ResourceDataPanel for asynchronous reads, cancellation and local retry.

- Storage Volumes now links consumers and mount details in a searchable, responsive inventory with five usage previews per page and local retry.

- Show application-wide mount status once, filter and page storage attachments, and prevent late volume readings from replacing newer usage previews.

- Keep Configuration commands together on narrow screens, remove repeated resource headings and shorten the startup declaration notice.

- Add name search, source filtering and paging to read-only Environment panels. Keep incomplete references from disrupting other rows and mask additional credential names.

- Group Device Registry enrollment profiles into responsive, paged cards with filters for kind, name, subject and grants.

- Add name search and paging to Configuration Store values and Secrets Vault secrets and certificates. Editors preserve drafts across pages and reveal invalid entries on save.

- Add an optional Event Broker activity widget and searchable, sortable Streams inventory. Cancel obsolete reads and clear previously visible streams on access denial.

- Show Device Registry presence counts and link to stale devices, prioritize device status in details, and share searchable inventory filters across Devices and SQL Server.

- Prioritize degraded, unknown and transitioning databases in SQL Server dashboard previews. Search the Databases pane by name or ID, filter by state and page through results without losing filters on refresh.

- Link RabbitMQ dashboard queue backlogs without consumers to searchable, paged Broker status results. Share responsive view controls with Topology and handle disconnected browsers during chart cleanup.

- Add searchable, paged Queues, Exchanges and Bindings views to RabbitMQ Topology with matching counts, full-width mobile text fields and larger touch paging targets.

- Count direct inventory matches across filters and groups, sort resource types by display name and preserve branch expansion when clearing a search.

- Group endpoint labels and addresses beside their copy controls, align multiple inventory copy buttons and tighten resource identity layouts on phones and wide displays.

- Keep numeric suffixes, warning icons and child counts visible in compact resource lists. Simplify touch commands and remove redundant single-action menus.

- Pair single-column dashboard widgets before full-width cards in extension defaults while preserving explicit host and saved layout order.

- Show container app capacity, replica repair issues and affected replica links on the dashboard using the same readings as Scale and replicas.

- Scale and replicas now separates assigned and running counts, highlights failed repairs, and puts runtime identifiers in expandable rows. Scaling and routing use the responsive InlineFormRow component and disable unchanged or conflicting updates.

- Container Deployment and Revisions show running capacity and active revisions separately from history. Both use a shared paged history with expandable details. Resource navigation drops obsolete loading results and handles browser disconnects during layout setup.

- Shared and container Monitoring tabs now show compact readings with source details on demand. Replica summaries isolate failed reads and show partial coverage. Pausing auto-refresh also pauses updates from the parent page.

- Recovery now opens alongside Health. The panel prioritizes restart status, failures and upcoming attempts, with automatic restart settings available on demand.

- Health supports search by check name and separate unhealthy and unknown filters. Mobile summaries use two columns. Polling history loads on expansion with local retry and readable timestamps.

- Usage keeps filters visible as options load, lets users clear a metric without losing the resource, and avoids repeated resource labels in inline summaries and trends.

- Metrics keeps Graphs and Stream in the active workspace, distinguishes the latest sample from aggregates, and shows counts without measurement units. Long names wrap and larger attribute sets expand on demand.

- Log details now adapt to available space, share responsive attributes with traces and keep resource navigation scoped. Leaving the view during log loading releases late sessions without reporting a read failure.

- Trace details bring the waterfall closer to the top with a single summary, an expandable service breakdown and larger touch targets for related logs and activity.

- Resource Activity keeps filters collapsible and wraps long actor names, severity and trace links on narrow screens. Event timestamps now include seconds.

- Dashboard previews name their destination panes and show a shared log source once, keeping individual links for mixed streams.

- System and resource dashboards show compact layout cards while editing, with larger touch controls and room to reorder widgets on small screens.

- System dashboard relationships now group sources by target and relationship type, with labeled arrows and paging through all visible connections. Resource dashboards retain their focused diagrams.

- Relationship previews keep the selected resource visible while paging through its neighbors. The system dashboard prioritizes complete connections and reports the number of connected resources.

- Needs attention follows the inventory alert rules, links failed operations to Activity, puts errors first and pages through all affected resources. Incomplete reads no longer show an all-clear.

- Resource inventory, dashboard and configuration share endpoint links and per-address copy feedback. Long addresses wrap in detail views. Clipboard errors reveal the complete address for manual copying.

- Quick settings and Notifications keep their open state and keyboard focus when switching between compact and desktop layouts. Both flyouts share positioning and scroll within short screens.

- The Recent traces widget shows distinct requests and links to the resource waterfall. Resource telemetry panes reuse the workspace heading. Quick settings uses a native color scheme selector to avoid a keyboard navigation failure.

- Trace waterfalls adapt to narrow panels, align the timeline with span bars and use consistent service colors in the inspector. Duplicate span IDs, cyclic parents and sub-millisecond spans are handled in the explorer.

- Traces pages through every trace in the loaded span window using the shared ResourcePager. Switching telemetry sources cancels obsolete reads. Service dependencies adapt to panel width and keep directional arrows visible.

- Metrics switches sources without waiting on earlier reads. Narrow summary cards give values more room, metric cells wrap large readings, and the Logs inventory wraps long names and distinguishes selection from hover.

- Usage statistics and recent samples now render one page at a time when expanded. The shared ResourceTableDisclosure component stacks labeled fields in narrow panels.

- Application storage, environment variables, replica slots and monitoring use responsive tables. Scale and replicas preserves the last complete snapshot on refresh failure and cancels pending reads when switching applications.

- Device Registry, Event Broker and SQL Server inventories use responsive tables. Narrow screens retain device details, stream counts and database links, with full-width names on small phones.

- RabbitMQ endpoint, queue, exchange and binding tables adapt to narrow panels. Broker status and topology keep previous results visible during refresh and flag stale results after a failed provider read.

- Environment deployment tables now show labeled fields in narrow panels. Resource links wrap without covering service IDs. Extensions can opt into this layout with ResourceTable and ResourceTableCell.

- Environment activity loads independently from the map and deployment details. Panels can retry failed reads while preserving the previous results. The Environment page now uses a compact mobile summary, shared graph controls and expandable relationship details.

- The resource graph fits short phone screens more closely and keeps its filters available in empty scopes. Loading and empty views no longer show an unused canvas and zoom controls.

- Narrow Relationships widgets group linked resources by relationship so dependencies and replicas fit on phones. Wide diagrams now give long names two lines.

- The Resource Host sample now links dashboard counts to a dedicated Service details pane with lifecycle state and dependency links. Extensions can use OperationsNavigation.CustomPane to build the same links as the shell. Running and Unknown state badges have stronger text contrast.

- On short screens, resource dashboards and operational tabs stay reachable while editing tags. The view switcher stays in reach and navigation resets the pane scroll position. Routine refresh timestamps no longer trigger live status announcements.

- Fixed resource lists shrinking to zero height with filters open on small screens. Filters and results scroll together, and resource links announce the name, state and type once.

- The full resource list keeps mapped endpoints and copy commands available on phones. Long names wrap, nested rows retain their tree alignment, and the return button stays beside the heading.

- Fixed a crash when dismissing a resource action menu with Escape and opening another menu. Fluent now handles dismissal in the inventory and Configuration.

- Resource navigation waits for the initial view list and stays in place across screen size changes. The compact picker uses scrollable links with keyboard navigation and avoids an intermittent menu initialization failure. Mobile navigation opens on demand and preserves the desktop sidebar preference.

- Choosing Stay in the compact section selector preserves the active editor and draft. Settings and Configuration adapt to the available panel width, and Configuration commands align with the form on wide displays.

- The mobile resource drawer gives names more room, shields the underlying pane from taps, and closes on Escape or a tap outside. It keeps filters and the desktop sidebar preference.

- Resource tabs switch to a menu when they no longer fit on one row. The Dashboard shortcut stays beside the menu, and custom panes show their icons in both layouts.

- Resource headers keep short names and commands on one row and show the tag count on narrow screens. The tags panel limits its width on large displays and respects read-only workspaces.

- Dashboard editing separates personal saves from organization publishing. Preview shared defaults before removing a personal override, cancel to keep your layout, and add or reorder widgets without shifting nearby controls.

- Dashboard previews flag warnings and errors and keep entries in place during refresh. Recent activity links to the affected resource’s Activity tab, and Recent logs links to the selected source. Panel backgrounds follow the Fluent palette during theme changes.

- Logs keeps source actions visible in narrow panels, exposes source metadata on demand, and uses the active theme for stream rows, selection and severity indicators. Switching streams hides stale entries and allows clearing the structured filter on plain-text sources.

- Service map and Dependencies share a compact toolbar and summary. Trace views show failed span counts, while declared dependencies show resource and connection totals.

- Metrics pairs values with their metric names on narrow screens. Metrics and Traces put source metadata in a shared, expandable Source details section.

- Telemetry Metrics now lists visible resources with recent metric points even when their provider omits metric support. Refresh discovers new sources without switching the selected resource. Metrics and Traces use singular and plural counts in summary text.

- Telemetry Traces preserves results and the inspected span across unchanged queries and presentation updates, while rejecting stale inventory reads after navigation or disposal.

- Telemetry Metrics retains results when parent parameters or display mode change without changing the source, and ignores stale inventory reads after navigation or disposal.

- Usage and Monitoring now share readable fallback labels for built-in metrics while preserving provider labels and unknown identifiers. Usage resolves display-name metadata per resource instead of borrowing labels from other resources.

- Usage now shares the standard panel header, separates filters from commands without an inset surface, and wraps header actions for narrow screens.

- Access Control now serializes access changes, protects the assignment form during commands, and ignores late command feedback after resource navigation or disposal.

- Usage now honors paused Auto-refresh during parent-page polling, still loads manual refreshes and changed filters, and shows pending refresh progress with a stable button label.

- Activity filters now expose accessible control names and keep typed draft values current without applying them until Apply is selected.

- Resource Activity now uses shared panel loading and local Retry feedback, retains events on failed refreshes, rejects stale resource/correlation reads, and applies filter edits only when Apply is selected.

- Resource Monitoring now uses the shared panel layout with local loading and Retry feedback, retained metrics on refresh failure, stale-response protection, and an Auto-refresh toggle that also suppresses parent-page reloads.

- Resource Health uses the shared panel header and refresh indicator, and turning off Auto-refresh now also stops reloads triggered by parent-page polling.

- DNS mapping cards use compact Open name mapping links instead of full-width resource pills, distinguishing management navigation from mapped endpoint links.

- DNS views now show local loading and retry feedback, preserve complete mapping snapshots during failed refreshes, and ignore stale responses when changing resources.

- Recovery now uses the shared panel and responsive details layout, with local loading and Retry feedback, retained snapshots on refresh failure, and stale-response protection.

- Resource graph header commands now align with the map by sharing its content width limit, including on large screens.

- Identity panels now load locally, retain the previous snapshot on refresh failure, and offer Retry. Provisioning-status errors stay within their section, overlapping polls coalesce, and stale reads or commands cannot update another resource view.

- The Identity view now includes outbound grants for the default resource identity alongside a configured named identity, so launcher-authored grants remain visible. Its empty state clarifies that identity is for outgoing authentication; receiving grants does not require one.

- Identity permission grants now use the same compact resource-reference links as Access Control, with wrapping names and separate type metadata.

- Access Control inputs now expose explicit localized accessible names, including the permission selector and custom permission field.

- Access Control now presents assigned principals as compact resource references with Fluent hyperlinks and separate identity metadata, replacing multi-line pills while retaining keyboard navigation and narrow-screen wrapping.

- The shared Access Control view now loads locally, retains its last complete snapshot during refresh failures, offers Retry, and prevents access mutations until data is current. Pending polls coalesce and stale resource responses are ignored.

- Configuration values and vault editors now present save and validation failures as accessible error alerts, distinct from success messages and removal warnings.

- Vault certificate generation now identifies malformed subject names with actionable subject-format guidance instead of reporting a host cryptography failure; existing drafts remain intact.

- Certificate generation now prepares material before updating the editor and marks unsaved changes only on success. Failed generation preserves existing draft values and prior dirty state. Thirty-seven targeted vault and navigation checks pass.

- Certificate uploads now show reading progress, disable edits while reading, preserve drafts on oversized or unreadable files, and mark changes only after a successful read. Late reads cannot modify a disposed pane. Thirty-four targeted vault and navigation checks pass.

- Vault editors no longer silently discard unnamed populated rows on save. Secret values, versions, certificate metadata, and existing entries require a name; validation preserves drafts without exposing their contents. Thirty targeted vault and navigation checks pass.

- Secrets Vault Secrets and Certificates panes now show explicit loading and local retry states. Successful saves followed by reload failures retain success feedback and allow read-only retry without resubmitting; failed saves retain drafts. Targeted vault and navigation checks pass.

- Configuration Store values now load behind an explicit panel busy state, show a local retry on load failure, and ignore stale resource-selection responses. Editing becomes available only after the complete values snapshot loads; targeted loading and unsaved-change tests pass.

- Event Broker stream panels now retain populated counts during refresh, use shared panel progress, avoid overlapping polls, and ignore responses after disposal. Five targeted loading tests cover retained rows, safe failure feedback, and resource switching.

- SQL Server database panels keep their count and rows stable during refresh, use the shared panel busy indicator, avoid duplicate in-flight loads, and ignore responses after disposal. Five targeted inventory loading tests pass.

- SQL Server database inventories now retain readable column widths on narrow screens and scroll within their panel. Verified seven populated database rows, including a long name and mixed states, at phone and large-screen widths in light and dark mode.

- Container app deployment feedback now preserves an accepted image-update result when the follow-up refresh fails, retaining the complete prior snapshot with a read-only retry instead of reporting deployment failure. Added coverage for retry behavior and failed-update draft preservation.

- Template exports now distinguish successful, warning, and incomplete results; incomplete previews remain inspectable without automatically populating the importer. Added regression coverage for export feedback and draft preservation.

- Template import edits now participate in unsaved-change navigation warnings. Exporting preserves an edited importer, failed applies retain pending changes, and Clear explicitly discards them. Template operations disable editing while busy, and format/scope selectors use accessible Fluent labels. Verified draft retention, failed-apply warnings, and Clear navigation in the live preview.

- Device desired-state edits now participate in unsaved-change navigation warnings, including a keep-editing/discard choice when returning to the device list. Shared Monaco and JSON editors expose value-change callbacks for draft tracking, including their text fallback. Successful saves clear only the submitted draft baseline. Verified refresh retention, navigation warnings, and save completion with the populated preview in desktop/mobile and light/dark layouts.

- Device details isolate identity lookup failures beside the identity reference with retry, preserving the device data, editor, and last resolved identity label. Pending duplicate lookups are coalesced and stale identity results are ignored.

- Device inventory now retains its list and selected detail editor during pending or failed refreshes, with scoped retry and in-panel progress. Successful responses replace the snapshot atomically, removed selections return to the list, and stale responses cannot overwrite another registry.

- Device enrollment profiles retain their last successful policy and resource labels while refreshing or after a lookup failure, with scoped retry and an in-panel progress indicator. Same-resource refreshes do not restart pending requests, and late responses cannot overwrite a new resource selection.

- Aligned resource references in Environment and device identity details with inline hyperlink styling; enrollment certificate and permission references use the same wrappable label structure.

- Polished resource Configuration details: startup dependencies use inline hyperlinks, and expanded troubleshooting sections retain consistent inner spacing with shared detail components. Verified populated views at phone and desktop widths in light and dark themes.

- Endpoint exposure actions load tunnel and load-balancer availability independently,
  keep DNS available during slow or failed lookups, and offer scoped retries.
  Failed balancer discovery no longer invents a fallback route action. In-flight
  refreshes are reused and stale resource-selection results are discarded.
  Four targeted component tests pass.
- Shared application resource properties now handle loading and dependency lookup
  failures locally, retain successful details during refresh failures, and use
  the non-shifting panel refresh indicator. Four component tests verify initial
  loading, safe retry, dependency links, snapshot retention, and selection races.
- `ResourcePanel.IsRefreshing` adds a Fluent progress strip and accessible busy
  state without shifting retained content. Deployment, revisions, monitoring,
  storage, and environment panes use it instead of inserting loading content
  during refresh. Verified unchanged panel geometry on desktop and phone in
  light/dark review, with 22 targeted pane tests passing.
- Application environment views now show local loading and retry states, preserve
  their last successful variable/reference snapshot after failed refreshes, and
  reject stale responses after resource navigation. Four component tests verify
  recovery, reference links, sensitive-value redaction, and selection races.
- Application storage now distinguishes loading and failed reads from missing or
  unconfigured storage, offers local retry, retains the last successful snapshot
  after refresh failure, and ignores responses for old resource selections.
  Four targeted component tests cover these states and recovery.
- Shared resource details now stack labels above values in narrow containers,
  improving long image references and identifiers on phones while preserving
  two-column desktop layouts. Verified populated deployment panels at 390px in
  light/dark themes and at 2400px, with no detail-list horizontal overflow.
- Container application deployment now handles loading and read failures within its
  panel, offers retry, preserves the last successful snapshot and same-resource
  draft, and prevents editing while data is stale. Late responses cannot replace
  a newer resource selection. Eight targeted loading and draft tests pass.
- Provider scaling and routing forms and the shared configuration-service creation wizard
  now use Fluent input labels, including conditional cookie fields, so their inputs
  expose accessible names consistently. Verified required endpoint validation and
  back/forward draft retention live, with desktop and phone layout checks.
### 2026-12-10 — Consistent container deployment form

- Use the shared bounded FormPanel for image deployment instead of a full-width inset surface; remove the obsolete dedicated form styles.
- Give Image and Requested replicas accessible names through Fluent field labels. Present unchanged image/capacity as information rather than a warning, retaining the disabled Deploy action.
- Verified populated deployment fields and revision details in light/dark mode at phone width, desktop layout, and wide revision panel limits. ResourceHost build passed.

### 2026-12-10 — Accurate container revision presentation

- Distinguish observed replica resources from recorded active revisions; count only explicit Running states and show missing revision/provisioning information as unrecorded.
- Prevent empty revision identifiers from selecting an unrelated failed deployment as current.
- Add local loading and retry states, preserve completed snapshots, and ignore obsolete loads when selection changes or the pane is disposed.
- Five component tests cover initial loading, failed history, empty history, mixed replica states, and empty revision identifiers.

### 2026-12-10 — Keyboard access to provider table columns

- Make shared ResourceTable scroll regions named and keyboard-focusable, with a visible focus outline, so narrow-screen users can reveal off-screen columns with arrow keys.
- Reviewed populated container monitoring at desktop, wide-screen, and phone widths in light/dark mode. Panels retain bounded widths, summary metrics wrap, and unavailable replica readings remain distinct from zero.
- Verified horizontal keyboard scrolling and focus in both themes; the ResourceHost sample build passed.

### 2026-12-10 — Keep container monitoring stable during refresh

- Container monitoring now displays initial loading and local retry states instead of briefly claiming the resource is unavailable or allowing provider failures to escape the pane.
- Preserve the last complete set of readings during refresh and failed refresh, with explicit staleness feedback. Ignore late responses after resource navigation.
- Added component tests for pending lookups, generic failure messages, retained snapshots, and selection races.

### 2026-12-10 — Verify lifecycle summary presentation

- Live-reviewed loaded, refreshing, empty, loading, unavailable, and retained-snapshot status widgets in light/dark mode at desktop width, and checked responsive count wrapping at phone width using a temporary component fixture.
- Empty inventory now says that no resources are present instead of suggesting investigation of a nonexistent resource.
- Removed the temporary review route after verification and added an empty-state copy regression assertion.

### 2026-12-10 — Consistent system lifecycle totals

- Use shared inline summary metrics for system resource totals and lifecycle counts, retaining a distinct No lifecycle category.
- Show loading/error feedback instead of a misleading zero when inventory is unavailable; retain existing counts with a stale-inventory notice on refresh failure.
- Add rendering coverage for unavailable, empty, retained, and mixed lifecycle inventories. Live visual verification of the updated summary remains pending.

### 2026-12-10 — Verify recent trace previews end to end

- Live-checked eight ingested synthetic spans on a stopped resource at 1600px and 390px in both themes, including long names, older dates, internal keyboard scrolling, and direct navigation to the exact trace details.
- Empty recent-signal widgets now omit the scroll region, avoiding an unnecessary keyboard focus stop.
- The isolated review host was stopped after verification; no workload or tunnel was started.

### 2026-12-10 — Improve recent signal previews

- Link recent trace entries to their exact trace in the telemetry explorer and order bounded signal snapshots newest first.
- Include dates for older entries, expose full timestamps, and provide keyboard-scrollable previews with wrapping messages and inline trace links.
- Add regression coverage for ordering, escaped trace IDs, case-insensitive visible-resource matching, and date-aware timestamp formatting. Live visual checks remain pending.

### 2026-12-10 — Verify populated attention widget layouts

- Render attention resource names as inline navigation links instead of raised buttons, with wrapping for long names on narrow screens.
- Live-checked the actual dashboard with a temporary 15-resource fixture at 1600px and 390px in light/dark mode, including unhealthy running resources, absent lifecycle state, overflow counts, and keyboard scrolling. The list remained horizontally contained.
- Removed the temporary review route after verification.

### 2026-12-10 — Explain dashboard attention states

- Use shared resource rows and icons in the attention widget, with separate unhealthy-health and lifecycle indicators so a running unhealthy resource clearly explains why it appears.
- Preserve absent lifecycle state, bound the list height, and support keyboard scrolling with a visible focus outline.
- Verified five component-rendering cases and the development-host build; live visual verification remains pending.

### 2026-12-10 — Relationship preview completeness

- Resource and system dashboards now report the displayed/total resource count when their relationship preview exceeds 24 cards and direct users to the full graph.
- Match dependency, parent, and owner references case-insensitively so valid neighbors are not silently omitted; keep the selected resource first.
- Add rendering coverage for large resource/system previews and mixed-case relationship references.

### 2026-12-10 — Bounded dashboard relationship diagrams

- Keep direct resource relationships visually separate: route connections through the gutter instead of behind unrelated cards, and correctly bind the selected resource in dashboard widgets.
- Bound dense diagrams with keyboard-accessible scrolling while retaining shared resource icons, state indicators, and relationship styles.
- Verified populated two-target and twelve-dependency dashboards in light/dark mode at desktop and phone widths; added five layout/rendering regression cases and extension-author guidance.

- Resource creation uses a Fluent-labeled, immediately updated shared name field. Verified keyboard entry, required-name validation, and back/forward preservation in the live wizard.

- Development tunnels support multiple temporary mappings and dashboard start/stop actions. Endpoint views identify tunnel ownership and target mappings, compact resource hints include addresses, and the sample covers two local targets. Wizard drafts preserve additional mappings; reserved mode remains single-port.

- Live-tested the DevelopmentTunnels sample and fixed standalone tunnel target dependencies and URL detection for Microsoft CLI 1.0.2214. Verified restricted forwarding, list/dashboard links in both themes, and mapping-removal cleanup; added a repeatable sample walkthrough and documented verification limits.

- Development tunnel creation now produces one provider-backed network resource, using shared virtual-network reconciliation and endpoint projection. Existing two-resource templates remain supported.

- Resource lists and dashboard endpoint widgets show all observed addresses, including active development tunnels, with exposure labels, hyperlinks, and copy actions.

- Gate development-tunnel setup shortcuts and the creation gallery on resource-definition support advertised by the connected Control Plane. Added container-app endpoint regression coverage, retry feedback for catalog failures, an opt-in extension availability flag, and provider setup documentation.

- Wrapped log messages retain their own flexible column on wide screens and span
  the message row on small screens.

- Notifications and Quick settings share consistent spacing in desktop and mobile headers.

- Log explorer selection loads and manual refreshes are serialized. Routine
  workspace updates no longer reopen or cancel a pending log read.

- Selecting a log source preserves the active resource or replica filter instead
  of unexpectedly returning the Resource selector to All resources.

- Dashboard and shared resource status summaries show the same pending lifecycle
  progress as the resource list instead of showing the previous observed state.

- Local container replicas now receive resolved workload environment values,
  including service discovery and workload identity, on orchestrated and direct
  lifecycle paths. Local connection URLs are adapted for container access, and
  command errors redact environment values.

- Local container apps preserve configured telemetry ingestion paths and query
  strings when rewriting loopback endpoints for container access.

- Service-map cards distinguish observed traces from health/activity and highlight
  neighboring services and connections on hover or keyboard focus.

- Telemetry Service map combines Map and Dependencies tabs with shared data and
  filters. Existing dependency URLs still select the full list directly.

- Service-map sidebar highlights the ten busiest request paths with a link to
  the complete dependency list. Flowing dashes replace crowded static markers.

- Service-map flow density and speed now scale with observed throughput, with
  bounded intensity and existing idle/reduced-motion handling preserved.

- Service map distinguishes active, idle, paused, and stale connections, retaining
  quiet paths with last-request timing and stopping misleading flow animation.
- Service map adds draggable nodes and canvas pan/zoom, preserving manual layout
  across telemetry refreshes and restoring automatic fitting with Reset view.

- Service map uses reusable resource-style node cards with Fluent icons and status
  dots. Connection details show observed error percentage and p95 latency beside
  throughput and average latency.

- Resource, environment, and service graphs share accessible Fluent graph controls.
  Service map adds zoom/reset, fits narrow screens, and uses shell theme colors.

- Service map adds a five-minute traffic window, automatic refresh/pause, observed
  calls/s on directional connections, and busier-path emphasis. Sampling and
  the 1,000-span query cap are explicitly disclosed.

- Service map retains standalone observed services, resolves unnamed service
  connections by resource identity, and avoids duplicate child-span edge counts.

- Resource graph tooltips omit absent endpoint and state values instead of
  displaying literal null values.

- Resource graph renders before inventory loading, offers a local retry on
  failure, and retains its previous snapshot when refreshing fails.

- Trace source choices remain available after filtering or empty results, so users
  can switch between observed workloads without returning to All sources first.

- Added checked-in C# launcher and host environment configuration for administrator-owned branding, light/dark theme tokens, logos, trusted stylesheet overrides, and non-secret extension settings. Renamed user preference components to ColorSchemeSelector and AccountColorSchemeSelector, preserving saved Light/Dark/System choices, and added a customization guide covering supported tokens and CSS hooks.

- Logs keeps a usable entry viewport on narrow screens, wraps its compact
  toggles, and stacks selected-entry details below the list instead of squeezing
  both into a fixed-height panel. Its heading now identifies the Telemetry area.

- Resource graph uses a bounded canvas on large screens and wraps its toolbar
  options on small screens. Initial layout and Reset view fit the visible nodes,
  while manual zoom and pan survive routine refreshes and resizing.

- Metrics charts no longer clip inside a fixed-height log viewer. Graph layouts
  use the standard bounded panel width, summary cards include metric icons, and
  the stream keeps a wide, keyboard-focusable scroll area.

- Metrics now renders before loading inventory and data, handles failures with a
  local retry warning, and retains the last successful results on refresh errors.
  Source changes discard old results and ignore responses from earlier requests.

- Traces shows its loading surface before the initial query and preserves the
  inspected trace during refresh failures, with a local retry warning and an
  explicit indication that previous results may be stale. Resources with received
  spans appear in the source selector, and trace drill-down works even when the
  resource has not declared trace support. On small screens, trace summaries wrap
  and span details flow vertically with a horizontally scrollable waterfall.

- Dependencies and Service map use shared summary cards with icons, render before
  loading data, and retain the last successful graph with a local Retry action
  when refresh fails. Declared-dependency empty states now explain topology setup.
  Mobile request connectors stay within their rows instead of crossing cards and headings.
  Graph workspaces have a bounded desktop width and readable, scrollable mobile maps.

- Logs renders before initial source discovery, shows shared loading indicators,
  and provides local retry when sources cannot be discovered. The Sources table
  supports keyboard scrolling; refreshing its inventory does not start a stream.

- Added Rebuild and Rebuild and restart actions for supported host-run application source configurations, provider-owned build execution and failure handling, JavaScript/Python build configuration helpers, and development-loop button documentation with follow-up guides tracked.

- Added contextual Configure dev tunnel shortcuts on application endpoints, with preselected targets and optional immediate startup, saved-configuration retry handling, and usage documentation.

- Usage summaries use the shared raised cards and icons, and trend sections use
  the common headings instead of separate Usage-specific typography. Summary
  icons remain visible in narrow cards, using a smaller title-row placement.
- Resource Usage uses the same panel layout as the standalone workspace without
  a redundant enclosing card. All usage is a navigation link, and provider
  replacement tabs retain their own layout choice.

- Usage detail sections show disclosure markers, and their bounded scrolling
  tables support keyboard focus with visible focus rings without widening the
  page on phones. Sample timestamps
  expose the full date and time.

- Usage trend cards now use the shared panel and header components, with local
  render-error recovery and wrapping resource names. The unfiltered workspace
  no longer offers a redundant All usage action.

- Usage summaries no longer mix unrelated metrics or units, and percentage
  signals are averaged rather than summed. Cards identify the summarized signal;
  sample sums remain in detailed statistics instead of trend-card totals.

- Usage charts now show observations only; linear estimates are separately
  expandable and explain their limitations. Shared sparklines keep consistent
  line thickness at different panel widths.

- Bounded Usage workspace width, removed its duplicate overview heading, and
  made metric panels and filter controls adapt to their available container width.

- Usage renders before fetching its snapshot, keeps results visible during
  refresh, and offers retry on failure. Filter changes invalidate older requests
  so late results cannot replace the selected resource or metric.

- RabbitMQ dashboard counters now show a local loading indicator and retry
  action, retaining the last successful counters and charts when refresh fails.
  Provider error details are not displayed in the widget.

- Dashboard widget content activates after the dashboard structure renders, with
  a per-widget loading placeholder and retryable rendering boundary. Logs, traces,
  and activity widgets retain their entries during refresh and offer local retry
  when their data source fails.

- Telemetry renders navigation and panel structure before fetching data, with
  reusable Fluent loading indicators. Shared panels now isolate descendant
  rendering failures behind a local, sanitized retry boundary.

- Shared activity links place secondary metadata below their main text in narrow
  panels, keeping service names readable without dropping timestamps or counts.

- Telemetry overview now distinguishes loading and failure from empty results,
  offers refresh and retry, and retains the last successful snapshot when a
  refresh fails.
- Bounded the Environment map height and added automatic graph fitting. Manual
  zoom and pan remain stable until Fit map is chosen, which frames the complete
  graph instead of resetting to an arbitrary 100% scale.

- Environment keeps the map and summary visible while grouping revision,
  deployment, and replica details into expandable sections with counts. The
  workspace is bounded on large screens and relationship rows fit narrow panels.

- Bounded the Telemetry overview to a readable content width, with responsive
  navigation and observed-service panels. Removed duplicate header destinations
  and fixed shared activity rows overflowing on long service names.

- Narrow summary metric cards now give text the full card width instead of
  reserving a column for a decorative icon, reducing wrapping and vertical
  space on health and other shared pages.

- Health check details use the effective HTTP probe configuration and omit HTTP
  fields for provider-native probes. Returned checks with serialized provider
  metadata now retain their observed status in the shared check list.

- Environment health now distinguishes initial loading and failures from an empty
  inventory. Refreshes update inventory, results, and history together, preserve
  the last complete results on failure, and prevent overlapping requests.

- Hardened resource health loading against navigation races. Refresh failures
  retain the last results with a safe retry message, and automatic polling
  starts only after interactive rendering.

- Redesigned health views around a searchable, status-filtered resource list and
  shared expandable check summaries. Failures appear first; endpoint, timing,
  scope observations, and polling history remain available on demand. Added
  mixed health results to the opt-in design preview.

- Updated UI regression fixtures to register Fluent services for stream-panel
  commands and exercise an actual configuration-value edit before expecting an
  unsaved-change warning.

- Event Broker streams distinguish loading, failed lookups, and empty results.
  The panel offers refresh/retry, preserves existing streams during refresh,
  and ignores responses for a previous resource selection.

- RabbitMQ dashboard widgets clear previous broker counters and errors when
  switching resources, retain counters during same-broker refreshes, and expose
  loading progress to assistive technology.

- Added Resource Manager creation for development tunnels with explicit URL lifetime, access policy, and target endpoint selection. Documented launcher configuration, reserved-provider setup, CloudShell remote access, discovery, lifecycle, and remaining live-verification limits.

- Added an opt-in authenticated CloudShell WebUI tunnel target, discovered from the actual bound loopback address. Host settings and the C# foreground launcher can start its tunnel; host shutdown withdraws readiness and stops sessions while retaining reserved identities.

- Added temporary/reserved URL and restricted/public access configuration across launcher languages. Reserved Dev Tunnels attach without changing provider ports or ACLs; startup verifies the requested port and access policy and never falls back to a temporary URL.

- Recorded independent tunnel URL lifetime, activation, and access choices,
  plus opt-in remote management of the CloudShell WebUI. Implementation remains
  tracked in the development tunnels proposal (ADR-20261203-004).

- Fixed Dev Tunnels forwarding URL parsing for CLI output containing multiple
  public URLs and a traffic inspector link. Standard HTTPS forwarding is preferred;
  inspector and credential-bearing URLs are excluded.

- SQL Server database views distinguish pending lookups from unavailable resources,
  retain existing rows during refresh, and report recoverable inventory failures
  without presenting them as empty results. Older responses cannot replace a
  newer resource selection.

- Event Broker stream tables keep headings intact on narrow screens while
  allowing long stream names to wrap within their column.

- Device inventory now uses a compact summary list in narrow panels and keeps
  its comparison table on wider screens. Device names open details directly,
  without scrolling to a separate actions column.

- Device Registry enrollment profiles now link to certificate vaults and grant
  target resources, with permission identifiers on separate wrapping lines.
  Loading and retryable failures are distinguished from unavailable resources.

- Moved density to Quick settings with explicit desktop/touch guidance.
  Compact tightens the main navigation while Comfortable retains its prior layout.
  Comfortable increases resource-list rows, panel and table spacing, and command/input
  targets; shared provider components inherit the selected density immediately.
  Existing saved density preferences are retained.
- RabbitMQ topology headings now wrap at word boundaries, with wider scrollable
  columns on small screens so labels such as Messages remain readable.

- Added TypeScript/JavaScript, Java, Python, and Go helpers for Dev Tunnels,
  virtual-network public endpoint mappings, and explicit consumer discovery.
  All five launcher languages verify the same exposure contract fixture.

- RabbitMQ Broker status and Topology now use shared panel headers, keeping
  refresh controls aligned with bounded content and wrapping actions on phones.

- Aligned TypeScript and Python launcher environment-variable serialization with
  the shared top-level ResourceDefinition shape and parity fixture.

- Resource workspace loading, failed refreshes, and empty inventories now have
  distinct messages. Initial loading no longer suggests that a resource was
  removed, and refresh failures direct users to retry rather than reporting
  an empty resource list.

- Resource detail navigation now shows a loading status until its initial resource
  and view lookup completes, avoiding a flash of Configuration controls and a
  false resource-not-found message when opening operational panels.

- Configuration Store navigation warnings now clear when edits are reverted or
  draft rows are removed. Unnamed values are validated before saving instead
  of being silently discarded, and restored values clear deletion notices.

- Added a temporary Dev Tunnels endpoint-mapping provider to the local development
  host, C# exposure/discovery handles, observed resource projection, and the
  DevelopmentTunnels launcher sample. Authenticated access is the default;
  anonymous access is explicit. Relay health beyond process liveness and richer
  management/launcher parity remain pending (ADR-20261203-002).

- Unified Configuration Store values and Secrets Vault secret/certificate editors
  with shared panels and a single header for Add and Save commands.

- Made Event Broker stream tables adapt to narrow panels, keeping counts and
  timestamps visible alongside wrapping stream names.

- Added explicit observed endpoint selection for service discovery, with exact
  target/network/mapping matching and no local fallback. C# builders emit portable
  endpoint references consumed by ASP.NET Core, JavaScript, Java, Go, and Python
  discovery resolvers. Provider observations and Dev Tunnels runtime are separate
  follow-up slices; see ADR-20261203-002.

- Fixed Event Broker stream reads in local development to use scoped service
  credentials when an issuer is available, even when UI sign-in is disabled.

- Recorded development tunnel design: shared endpoint exposure, Dev Tunnels as
  the first provider, launcher authoring parity, and explicit public mapping
  selection for service discovery (ADR-20261203-002).

- Added populated Event Broker pane rendering coverage through a local HTTP
  endpoint, including long stream names, counts, timestamps, and protocol links.

- Unified Event Broker protocol and stream sections with shared resource panels,
  retaining locally scrollable tables and consistent section spacing.

- Unified Devices and SQL Server database inventories with shared panel headers
  and empty states. Long resource identity links now wrap within table columns
  rather than pushing neighboring values out of view.

- Coordinated settings and notification flyouts in desktop and mobile headers:
  opening one dismisses the other, both dismiss on navigation or outside click,
  and explicit close retains trigger focus.

- Removed synthetic Running state from built-in logical networks, including the
  host network, which do not report lifecycle observations.
- Kept resources without lifecycle state out of the Unknown state filter and
  removed their placeholder status text from relationship diagrams.

- Reduced compact resource rows to status indicators with accessible labels and
  hover hints. Resources without a reported state no longer show an unknown dot
  or placeholder status; explicit Unknown and lifecycle progress remain visible.

- Flattened Device Registry enrollment sections within Configuration and reused
  shared responsive property rows for policy and profile details.

- Unified Device Registry detail, twin, property, and claim sections with shared
  panels and responsive property rows, retaining bounded widths and wrapping
  action groups for narrow screens.

- Allowed descriptive Environment values and Storage status columns to wrap
  instead of inheriting compact action-column styling. Extended opt-in design
  previews with long environment values and a linked simulated storage volume.

- Aligned shared resource Configuration, Environment, and Storage views with
  reusable panels and responsive property rows. Added an embedded panel variant
  for sections already inside a shell panel, avoiding nested borders and shadows.

- Unified container app deployment and revision panes with shared resource
  panels and flat responsive property rows, replacing nested summary boxes
  and removing their one-off CSS. Section headings, status placement, spacing,
  and bounded widths now follow the common pattern.

- Aligned RabbitMQ Broker details, endpoint contracts, and management guidance
  with shared resource panels and responsive property rows; removed repeated
  state text from the summary.

- Aligned container app scaling, routing, and replica panels with the shared
  resource-panel pattern. Added `ResourceDetails` for responsive label/value
  summaries, used by scaling and monitoring and available to UI extensions.
  Settings and resource Configuration now share a bounded tab-content panel,
  with an explicit full-width option for data workspaces.

- Consolidated language and color-mode choices into a quick-settings flyout with
  an All settings link. On compact screens the gear and notifications sit on the
  right, with the navigation toggle on the left. The environment moves into the main menu and
  remains visible as the mobile header subtitle. Resource header
  commands become labeled icon controls and density is hidden on phones.

- Added shared responsive resource-view navigation: phones use a current-view
  menu with view icons and a Dashboard shortcut instead of several rows of tabs,
  while desktop links and navigation guards
  retain their existing behavior. Provider views automatically join both layouts.

- Aligned RabbitMQ Broker status and Topology with shared resource panels and
  metric cards, keeping observation times as secondary context and removing
  duplicated provider-specific panel and counter styling.

- Added a reusable resource panel and quiet inline metric summaries for provider
  authors. Container monitoring and RabbitMQ/SQL Server widgets use the shared
  patterns; extension guidance includes a CSS-free composition example.

- Narrowed resource tab panels to a shared 72rem content width for readable
  summaries and charts on large monitors, preserving the existing dashboard width.

- Clarified container replica monitoring with readable traffic/status cells,
  accurate running counts, and explicit partial-telemetry summaries. Added opt-in
  populated and unavailable monitoring samples for UI review.

- Improved container application revision summaries, bounded scale/routing forms,
  and replica table readability; added an opt-in three-replica design preview.

- Improved Device Registry enrollment-policy readability with separate value lists
  and pane-responsive profile sections instead of a cramped five-column table.
- Fixed the Event Broker Streams pane crashing when the built-in token service
  is unavailable. Protocol endpoints now use shared links, unsupported metadata
  columns are omitted, and stream tables wrap names and format large counters.
- Improved Device Registry inventory readability and bounded device detail panels.
  Twin editors now stack based on pane width; the opt-in preview includes populated
  devices and twins for repeatable responsive and theme checks.
- Improved RabbitMQ topology with a responsive summary, readable numeric counters,
  and wrapped queue names and binding keys. The opt-in resource-host preview now
  includes populated topology for repeatable wide/narrow and theme checks.

- Improved Configuration Store and Secrets Vault editors with bounded form widths,
  pane-aware secret row wrapping, and distinct certificate record surfaces in
  both themes. Draft counts no longer imply that unsaved entries are stored.
- Bounded dashboard and provider-panel content on large screens, with stable
  RabbitMQ chart heights and a six-column broker summary on wide displays.
- Improved populated provider views: RabbitMQ queue-depth charts keep message
  totals and consumer counts inside the chart, stack labels and bars in narrow
  panels, and expose full queue names and counters in tooltips. SQL database
  tables now use the same Degraded state label as inventory and dashboard widgets.

- Aligned dashboard status, relationship tooltips, and resource icon tooltips
  with registered resource type display names. Status summaries now identify
  lifecycle and health separately, wrap on narrow cards, and dashboard management
  modes use readable labels.

- Kept active resource filters visible and individually removable in the full
  inventory and compact side list, including when the filter area is closed.
  Empty results now explain how to recover and provide a direct Clear filters
  action; whitespace-only searches do not count as active filters.

- Added default container naming for SQL Server runtime mappings that omit an
  explicit name. Start, stop, and restart discover and verify owned containers
  across handler recreation and resource renames. Explicit mappings and unmapped
  resource behavior remain unchanged; configured runtime definitions are not mutated.

- Migrated managed Traefik containers to shared environment/resource/identity/ingress
  names and ownership labels. Start, stop, and delete now discover and verify
  current/legacy containers before runtime mutations. Unlabeled or conflicting
  containers block the action; Docker host selection remains provider-owned.

- Migrated automatic RabbitMQ container names to the shared default convention.
  Lifecycle actions and logs resolve legacy/current containers consistently and
  verify resource and environment ownership before use. Explicit broker mappings
  retain their names; ambiguous or unavailable discovery blocks mutations.

- Added the shared `ResourceContainerNames` provider helper with a built-in readable
  environment/resource/identity/role convention and host-length validation. Container
  apps reuse it without changing their generated names. Configuration Store, Secrets
  Vault, and Device Registry backing containers now use it by default and discover
  owned legacy/current containers before start/stop, including after resource renames.
  Failed discovery, conflicting names, or unverified ownership block mutations.

- Improved container discovery metadata across the shared host command adapter:
  resource-targeted containers carry `cloudshell.managed=true`, stable resource
  names are separate from display names, and container-app replicas/ingress and
  built-in backing services report their runtime roles. No native host groups are fabricated.
- Implicit container apps now use environment/resource-readable replica and ingress
  names with a stable identity suffix. Name discovery adopts owned legacy containers
  and existing readable names after a resource rename; failed discovery or conflicting
  ownership blocks mutation. Explicit runtime names are preserved.

- Added display-safe field summaries to unsaved-change confirmation. Deployment,
  scaling, routing, and default container-host settings now compare actual draft
  values against their saved baseline, so reverting changes clears the warning.
  The dialog shows saved/proposed values only for explicitly display-safe fields;
  other changed fields are named without exposing their contents.

- Extended unsaved-panel protection to container application deployment, scaling,
  routing, and default container-host settings editors. Refreshes preserve pending replica and session-affinity
  edits, saving one form retains the other draft, and an intentionally cleared
  deployment image is no longer silently restored during a parent render.

- Added shared unsaved-change confirmation for route and resource-panel navigation,
  covering dashboard layouts, tags, configuration Apply forms, Configuration Store
  values, and Secrets Vault editors. Stay preserves drafts and busy saves block
  internal navigation. Fixed configuration fields resetting on parent rerenders
  and retained tag drafts when their panel is collapsed. See
  [unsaved navigation protection](docs/hosting-model.md#unsaved-navigation-protection).

- Added destination-bound Control Plane client bundles with explicit host-owned
  authorization/credential resolution. Resources, operational data, settings, and
  tag palettes share one immutable destination binding. Concurrent connections do
  not retarget each other; the default transport disables redirects and cookies.
  UI switching and tenant access policy remain separate work. See
  [destination-bound clients](docs/hosting-model.md#destination-bound-clients).

- Added an opt-in validated environment connection catalog for shared on-premise
  UI hosts. Local development retains its existing single-environment behavior.
  Catalog entries are immutable snapshots with explicit defaults and no embedded
  credentials. Destination-bound switching and access checks remain future slices.
  See [environment connections](docs/hosting-model.md#environment-connections) and
  [ADR-20261203-001](ADR.md#adr-20261203-001-give-each-tenant-environment-its-own-control-plane).

- Tag saving and resource creation now include pending tag input after validation;
  going back from wizard review preserves it instead of silently dropping it.

- Added separate editable resource tags and read-only system labels, with fluent
  builders, creation drafts, resource-header editing, template round trips, persistence
  and API/client projection. Tags support standalone values and an optional
  key/value convention, with environment-wide palette overrides. Metadata editing
  lives in the resource header; compact rows keep tags in hover hints.
  Resource lists display pills, support common filters
  behind a content-sized responsive filter panel, and group by resource type name. Container creation
  commands carry instance/environment discovery labels. See
  [ADR-20261202-010](ADR.md#adr-20261202-010-separate-user-tags-from-system-owned-discovery-labels).
- Added opt-in automatic startup recovery for persisted lifecycle intent, honoring
  stopped dependencies and requiring provider ownership-safe replay. See
  [ADR-20261202-009](ADR.md#adr-20261202-009-recover-persisted-lifecycle-intent-only-through-safe-runtimes).

- Added opt-in durable process ownership for executable, language/backing-service
  and local replica/proxy runtimes. Replacement controllers verify surviving
  process identities before adoption; competing hosts and ambiguous journals
  block duplicate launches. Retry budgets persist, and replica adoption rebuilds
  the proxy after readiness checks. Live POSIX crash/replacement tests cover
  Development and Production settings. Automatic boot replay, mount-lease recovery
  and Windows live verification remain separate work. See
  [ADR-20261202-008](ADR.md#adr-20261202-008-fence-durable-process-adoption-with-local-ownership-journals).

- Added local-container replica/proxy supervision parity: per-resource lifecycle
  serialization, bounded whole-unit recovery, readiness/bind gating, independent
  proxy lifetime and host shutdown cleanup. Verified with live process fixtures
  in Development and Production environments. See
  [ADR-20261202-007](ADR.md#adr-20261202-007-supervise-local-process-replicas-and-proxy-as-one-unit).

- Added shared process supervision for .NET, JavaScript, Python, Go, Java and
  the four process-backed platform services: serialized lifecycle commands,
  bounded opt-in crash recovery, graceful stop, startup cleanup, host shutdown
  ownership and failure/transition state projection. See
  [Process supervision](docs/resources/process-supervision.md) and
  [ADR-20261202-006](ADR.md#adr-20261202-006-share-supervision-across-owned-process-adapters).

- Added generic executable Stop/Restart dispatch, observed exit states, bounded
  opt-in crash recovery, graceful shutdown with forced termination fallback and
  hosted shutdown cleanup. Volume attachments are released on exit without
  deleting data. Corrected stale detached-lifetime/logging documentation. See
  [ADR-20261202-005](ADR.md#adr-20261202-005-bound-executable-recovery-and-keep-runtime-ownership-explicit).

- Verified shared identity setup against live Keycloak, including idempotent
  role-mapper setup, and removed provider response bodies from sample diagnostics.
- Added opt-in local-process executable volume attachments with safe link cleanup,
  retained backing data and rejection of read-only or unsafe targets. Enabled the
  adapter in the local development host. See [ADR-20261202-004](ADR.md#adr-20261202-004-make-process-filesystem-attachments-explicit-and-writable-only).

- Connected graph identity-setup operations to the host's provider-neutral setup
  pipeline, with explicit provider/resource attachment checks and identity setup
  permission projection. Missing handlers and failed setup now report errors.
- Local container apps now materialize declared filesystem volume mounts instead
  of ignoring them, preserve read-only intent, and reject invalid paths or remote
  host-local attachments. SQL Server and RabbitMQ can attach host-provisioned
  `storage.volume` directories. Lifecycle actions check mount permissions before
  startup; stopping a workload retains volume data. See
  [ADR-20261202-003](ADR.md#adr-20261202-003-bind-infrastructure-runtime-operations-to-host-owned-configuration).

- Added opt-in host runtime adapters for local-volume directory provisioning and
  count-only inspection of named host configuration sources. The standard local
  development host enables both. Provisioning is idempotent and preserves data;
  inspection never returns configuration keys or values. Custom development and
  production hosts choose their storage root and approved configuration sources.

- Completed provider-owned declaration wizards for executable applications,
  Identity Provisioning, Host Configuration Source, Virtual Network, Local/macOS
  Host Networking, and Local Volume. They preserve typed drafts across steps,
  validate critical inputs and mapper references, share YAML/JSON preview and
  submission builders, and explain host adapter requirements without claiming
  runtime readiness or automatically invoking operations.
  Correcting a required field now clears its step validation message without
  requiring another Next click, while creation failures remain visible.

- Template-backed creation wizards now offer a collapsed YAML/JSON preview in
  Review, above the navigation buttons, using the read-only Monaco viewer and
  the submission template builder. Deferred group IDs and uploaded package
  revisions are explicitly identified as submission-time values.

- Added provider-owned creation wizards for container apps, Docker containers,
  SQL Server, SQL databases, RabbitMQ, Docker hosts, and container hosts, with explicit
  runtime/edition choices, deferred groups, non-secret draft restoration, and
  create-only definition projection. Event Broker and Device Registry now use
  the service-endpoint wizard instead of template-only placeholders.

- Trace inventory and span loading now show safe, retryable failures, recover on refresh, and discard results from previous source selections. Trace polling starts only after interactive rendering and ignores late responses after disposal.

- Log stream startup failures now remain in the explorer as recoverable messages instead of escaping source-selection handlers and terminating the view. Added regression coverage for unavailable providers. Short log lists keep compact rows rather than stretching entries to fill the viewer.

- Deferred operations inventory and resource-monitoring polling until the first
  interactive render so Docker-backed pages can finish server rendering reliably.
  Added a static-render regression test and made ThirdPartyIdentity Compose
  readiness wait for realm import and local HTTP setup before provisioning.
  Updated the configuration-store smoke assertion for its existing creation wizard.

- Added shared default container host settings under Resource Management settings,
  including runtime kind, endpoint/connectivity overrides, persisted Control Plane
  state, configuration precedence, and split-host API/client support. Explicit
  hosts remain independent. See [ADR-20261202-002](ADR.md#adr-20261202-002-keep-implicit-container-host-settings-in-the-control-plane).

- Remote Docker endpoints now infer an all-interface published-port binding while
  local Docker retains loopback bindings. Explicit bind addresses remain authoritative.
  See [ADR-20261202-001](ADR.md#adr-20261202-001-infer-remote-docker-port-publication-defaults).

- Fixed RabbitMQ dashboard/topology management authentication for brokers with
  ordinary declared credentials while preserving managed bootstrap users and
  secret-free resource projections. RabbitMQMessaging now follows the launcher
  Control Plane URL for workload credentials and isolates helper state/data.
  Local-development identity discovery now follows the actual host URL before
  falling back to a launcher default.
  Updated ApplicationTopology and both RabbitMQ sample walkthroughs with
  prerequisites, startup, checks, authentication, and cleanup guidance.

- Added independent Docker service hostname and port bind address settings for implicit and explicit hosts. The container application, SQL Server, and RabbitMQ runtimes use the selected host for Docker commands and published endpoints. ApplicationTopology can use a remote SQL Server container through its Docker host settings. See [ADR-20261129-001](ADR.md#adr-20261129-001-separate-docker-service-addresses-from-port-bindings).

- Corrected log, trace, and metric resource selector bindings, included runtime producers in log resource filters, and clarified log loading/empty states and trace empty-state guidance. Replica filters now include parent-owned console sources.

- Resource Templates now uses the reusable Monaco code editor for editable imports and read-only exports, with YAML/JSON highlighting and automatic light/dark themes. Format changes preserve import text; export previews retain their actual serialized format.

- Added provider-owned Configuration Store and Secrets Vault creation wizards with required service endpoints, deferred optional groups, review, and tab-local draft restoration; creation uses existing resource template contracts and leaves resources stopped.

- Migrated packaged application creation (.NET, JavaScript, Java, Go, and Python) to the shared three-step wizard with non-secret draft restoration, deferred groups, package validation before review, and stable layout selections across parameter refreshes.

- Made provider creation entry pages consistent: selected-type headings, explicit wizard availability, and a Browse templates link for application, container-app, and generic provider types. Documented the provider wizard coverage gap.

- Hardened registration wizard validation and reviews: corrected errors clear during navigation, Name Mapping requires a DNS zone before review, custom DNS providers require an ID, and storage-owned volumes show their inherited provider and read-only group.

- Add Resource now opens a searchable gallery with resource-class tabs. Built-in registration forms use a reusable Fluent wizard with provider-defined steps, review, browser-tab draft restoration, and optional new groups deferred until final submission.

- Resource starts now use a saved, default-on automatic dependency preference; opting out opens a compact confirmation dialog shared by inventory, dashboard, and Configuration commands.

- Moved resource-list action confirmations into a Fluent dialog without navigation, with a dependency-first option for resources that declare dependencies. Added an opt-in delayed-start sample with provider-supported abort for lifecycle UX checks and explicit cancellation feedback. Lifecycle cancellation now ends the matching in-progress notification with an informational outcome.

- Aligned resource hierarchy connectors with parent icon centers in expanded and compact lists, using consistent indentation for nested resources.

- Kept resource-list command backgrounds transparent in both themes and lifecycle progress visible in expanded and compact lists, including locally executing actions. Other provider-enabled commands remain available during an operation.

- Restored resource-list attention icons for active operation failures, unhealthy checks, lifecycle/health mismatches, and degraded or unknown states. Widened the sidebar and separated widening the filtered list from hiding it to focus on a resource.

- Improved the expanded resource inventory with two-line resource identity, friendly type names, parent/child guides, inline lifecycle actions, and conventional endpoint hyperlinks with copy commands. Selecting a resource from the full inventory opens its dashboard; action confirmations remain visible in inventory mode.

- Added a shared, locally hosted Monaco JSON editor with read-only viewing, light/dark theme synchronization, syntax diagnostics and a text fallback ([ADR-20261126-003](ADR.md#adr-20261126-003-locally-hosted-structured-json-editor)). Device twin panes now show editable desired state beside a non-editor reported-state display with a copy button, stacking on narrow screens. Improved long-text wrapping in Event Broker tables.

- Kept authorized resource detail links working when a resource is hidden from the inventory by display preferences, including volumes opened from their parent storage pane.

- Added consistent, theme-aware icons to dashboard widget headings, including provider widgets, with an optional semantic icon contribution. Aligned storage and DNS resource links with Fluent navigation and clarified volume configuration commands.

- Moved Configuration Store Values, Secrets Vault Secrets/Certificates, storage status and inventories, application storage attachments, and DNS name mappings into operational panes. Added permission-aware pane-local saves that preserve drafts across refreshes. Ordered resource-specific panes directly after Dashboard and before shared operational views; Configuration remains last.

- Added persistent labels and responsive field alignment to configuration settings and secrets; kept certificate commands together in a wrapping action row. Restored populated Device Registry enrollment policy views through an explicit provider projection without exposing unrelated collections.

- Made the local Keycloak sample initialize both development realms through container loopback and bind its published HTTP port to localhost, avoiding Docker Desktop HTTPS-required failures.
- Restored the resource workspace read-only notice and hid creation links in read-only mode. Kept API error responses out of UI status-page re-execution so missing-resource POSTs retain their HTTP status instead of reporting an unrelated antiforgery error.

- Kept the replicated-container API as a separate solution workload instead of importing its web assets into the UI host, fixing the .NET 11 hot-reload asset build conflict. Widened shared detail labels for compact operational views, aligned replica links and state indicators, kept metric units together, and allowed metric descriptions to wrap. Reset the operations pane scroll position on navigation without remounting its menu.

- Migrated device inventory/twin operations, event streams, and container deployment, revisions, scaling and monitoring to resource operations panes. Retained setup editors in Configuration.
- Removed misleading hover backgrounds/pointers from read-only resource, usage and metric tables; kept feedback on actionable controls. Aligned device presence indicators and made certificate fields responsive with persistent labels and themed upload controls.

- Kept the resource configuration page mounted while switching views, avoiding menu flicker and transient resource-not-found content.

- Flattened embedded provider sections and RabbitMQ chart surfaces to avoid nested cards, aligned widget summary spacing, and added shared SQL database state indicators.

- Aligned the SQL Server dashboard database preview with compact resource lists: removed nested row cards, softened separators, and matched resource-link typography.

### 2026-11-26

- Added populated opt-in SQL Server/RabbitMQ widget previews. Fixed SQL widget style loading, long-label wrapping and complete state totals; clarified RabbitMQ chart scales and legends. Operations panes can own their layout, removing repeated provider headings and nested outer cards.

- Added explicit configuration-view and operations-pane UI authoring methods. Moved RabbitMQ Broker and SQL Server Databases into operations navigation, added provider pane icons and a default SQL Server database-inventory widget. RabbitMQ failed dashboard reads now always show an unavailable diagnostic.

- Use provider display names in resource headings, stack configuration setting fields on narrow screens, and reset pane scroll position when navigating. Phone-width headers give resource identity its own row.

- Removed duplicate Extensions framing in Settings, reduced narrow-screen settings summaries, wired Extensions reload, and added a direct template entry point to provider registration guidance. Empty-state text stays grouped in stretched panels.

- Tightened the shared resource heading and restored resource-kind subtitle typography beneath the resource name.

- Preserve configuration mode and supported operational tabs when switching resources.

- Consolidated resource identity in the shared operations header, retaining lifecycle, logs, delete, close, and apply commands inside configuration.

- Reused resource-graph node and edge styling in a static relationship diagram
  component with resource icons, status indicators, directed lines, and readable
  fixed-size nodes. Reopening a nested resource reveals its visible ancestors;
  collapsed branches containing the selected resource retain an accent marker.

- Added parent/child resource inventory disclosure and optional Resource Group
  sections, preserving readable children when parents are unavailable. Added an
  opt-in mixed-kind design fixture. Replaced inventory Expand text with reversible
  icons and corrected scoped telemetry pane rendering.
- Continued the theme/layout consistency pass across nested surfaces, activity
  colors, metric tables, empty states, Environment sections, Settings, account
  branding, and fallback pages. See [design review](docs/design-review-2026-11-26.md)
  for coverage and remaining provider-runtime checks.

- Removed the dashboard-specific canvas background so resource dashboards
  inherit the same default background as other operations panes, retaining
  shared widget surfaces and theme-aware panel shadows.

- Refined light-mode panels with white surfaces, soft shadows, and faint
  borders while retaining dark-mode surface contrast and white normal pages.
  Adapted provider sections, resource pickers, and configuration/deployment
  tiles; made RabbitMQ chart colors theme-aware and loaded provider-isolated
  styles from provider views.

- Extended the shared panel language to summary cards, Settings tiles,
  metric/usage panels, trace details, and empty states. Added inset surfaces,
  softer selection styling, compact headings, wrapping form actions, and
  light/dark semantic text colors; corrected compact page-heading alignment
  on narrower screens. Existing workflows and data-table boundaries remain.


- Added grid-based dashboard drag reordering in edit mode, retaining keyboard
  controls and Save/Cancel. Fixed selected operations tab icon contrast and
  introduced shared borderless panel surfaces with contrasting backgrounds and
  subtle shadows ([ADR-20261126-002](ADR.md#adr-20261126-002-shared-panel-surface-language)).

- Added Fluent icons to Dashboard, Logs, and Traces navigation in the operations
  workspace and inventory.

- Added matching lifecycle icons to the compact resource action menu.

- Removed outer padding for the resource operations workspace while retaining
  page gutters for Settings and other standalone pages. The workspace fills
  the remaining height below the shell header without a bottom gap.

- Replaced the default resource inventory/preview with a compact operations
  workspace: full-width inventory first, persistent compact resource list on
  selection, and system/resource dashboards with adjacent operational panes.
- Added hover/focus lifecycle controls, labeled command icons, and direct access
  to the existing Resource graph.
- Added composed widgets, type/host defaults, per-resource organization layouts,
  personal overrides, accessible reordering, and saved-layout recovery.
- Preserved standalone Observability and configuration workflows; moved standard
  and explicitly classified custom operational tabs into workspace navigation.
- Added RabbitMQ overview diagrams and separate broker-status/topology panes,
  plus a sample custom dashboard widget and operational pane.
- Added navigation, layout validation, organization authorization/persistence,
  and extension classification coverage. Decision:
  [ADR-20261126-001](ADR.md#adr-20261126-001).

### 2026-10-26

- Update Raven code highlighting for whole backtick and `@`-escaped identifiers, including function names and references; verify grammar-only rendering.

### 2026-08-31

#### Added

- Added a container-hosted MyServiceBus and RabbitMQ order-fulfillment sample
  with a Raven/.NET service using a namespace-level consumer function, a Java
  service, PostgreSQL transactional outboxes, replicated workloads, the
  published MyServiceBus monitoring collector and dashboard, and a complete
  Raven SDK installation and walkthrough README. A future MyServiceBus-specific
  CloudShell extension remains intentionally deferred.

#### Changed

- Projected single-replica container-app health checks through the declared
  endpoint instead of an unused replica-offset probe port.
- Reconciled orchestrator service routing after replica repair so recovered
  replicated container apps recreate their stable ingress without requiring a
  full application restart.
- Upgraded the MyServiceBus RabbitMQ sample's .NET packages, Java artifacts,
  monitoring collector, and enhanced dashboard to `0.1.0-preview.8`.
- Fixed local Docker container apps so single-replica HTTP workloads publish
  their declared endpoint directly and all replicas receive a stable logical
  resource-name network alias for container-to-container service discovery.

### 2026-08-24

#### Changed

- Made the public landing-page hero responsive across desktop, tablet, and
  phone widths. Tablet layouts now replace the fixed overlapping resource
  diagram with a compact card grid, phone layouts scale the cards and their
  contents together, and the site navigation collapses before it wraps on
  portrait tablets.

### 2026-08-22

#### Added

- Added a GHCR-first built-in service release job that publishes immutable,
  service-qualified Configuration Store, Secrets Vault, and Device Registry
  image tags before MyGet or NuGet.org package publication, then verifies clean
  pulls from the registry. Decision:
  [ADR-20260822-001](ADR.md#adr-20260822-001).
- Added a reusable released-CLI acceptance script that clears the expected
  Configuration Store image from the local cache, installs an exact CLI
  version, starts the YAML host, executes the resource start action, checks
  health, and verifies the owned container's image reference.
- Added a development-only local registry helper that runs an OCI registry on
  loopback, builds all three built-in services, publishes service-qualified
  tags, validates registry reuse, and prints the required host overrides.

#### Changed

- Documented the target Control Plane execution architecture: the CLI receives
  a resource template and Launchers produce one; either can launch a Control
  Plane distribution, discover its endpoint, and apply the template through
  the same Web API. Distributions may contain only the Control Plane or also
  the UI, while instance hosting and lifetime remain separate concerns. Current
  PID/state-file commands are explicitly identified as implementation
  precursors rather than the completed daemon contract.
  Decision: [ADR-20260822-002](ADR.md#adr-20260822-002).
- The host bundled into `CloudShell.Cli` now embeds same-version GHCR image
  references at pack time. Source-host process defaults and resource template
  shapes remain unchanged.
- Clarified NuGet.org as the release channel and MyGet as the development-build
  feed, added a MyGet CLI preview badge, and documented the essential package
  entry points without listing the complete internal package graph.

### 2026-08-14

#### Added

- Added locally buildable OCI images for Configuration Store, Secrets Vault,
  and Device Registry plus a single build script that produces a same-tag
  image set. All three images were locally built and health-smoke-tested.
- Added container-backed runtime controllers for the three built-in service
  resource types. They use owner-scoped typed container-host operations,
  read-only generated-definition mounts, loopback port publication, shared
  provider environment configuration, readiness checks, and cleanup
  diagnostics. Decision: [ADR-20260814-001](ADR.md#adr-20260814-001).

#### Changed

- Source builds of `CloudShell.LocalDevelopmentHost` retain process-backed
  built-in services, while the host bundled into `CloudShell.Cli` is compiled
  with container-backed Configuration Store, Secrets Vault, and Device
  Registry defaults. Host configuration can override the mode and image
  references without changing a resource template.
- Foreground CLI shutdown now gives the development host time to dispose its
  provider runtimes before forcing process-tree termination, allowing owned
  built-in service containers to be removed on Ctrl+C.

### 2026-08-13

#### Added

- Added the `CloudShell.Cli` .NET tool package with the matching published
  `CloudShell.LocalDevelopmentHost` payload, plus a top-level
  `cloudshell run [yaml]` command. The command defaults to `cloudshell.yaml`,
  uses project-local data and adjacent host settings, applies the template
  after readiness, inherits host terminal output, and owns foreground shutdown
  without daemon state. A zero-settings loopback run defaults authentication
  off, while adjacent host settings can opt in. Added `samples/YamlAppHost` with a YAML-declared
  ASP.NET Core project. Decision:
  [ADR-20260813-004](ADR.md#adr-20260813-004).
- Added a NuGet package workflow and an explicit package solution. The workflow
  assigns one lockstep CI prerelease version, produces ordinary and symbol
  packages, verifies the expected artifact set, restores the public package
  entry points from the local package output, and uploads the verified
  artifacts for review. A manually dispatched run can publish an explicit
  preview version to the public CloudShell MyGet feed, or a stable version to
  NuGet.org through Trusted Publishing, and then verifies a clean consumer
  restore from the selected feed.
- Added common preview package metadata, package-specific descriptions, a
  package README, MIT license and repository links, deterministic build and
  Source Link settings, symbol-package defaults, and package validation. The
  package workflow now builds assemblies with the requested package version
  and inspects every package manifest before allowing publication. Published
  versions are restricted to the `x.y.z-preview.n` prerelease form.
- Added first-class `AppleContainer` and `WslContainer` container-host kinds
  plus `UseAppleContainer()`, `UseWslContainer()`, and `UsePodman()` graph
  authoring helpers. Decision:
  [ADR-20260813-001](ADR.md#adr-20260813-001).
- Added an explicit `IContainerHostCommandAdapter` provider boundary with
  deterministic tests for provider-native adapter registration and argument
  adaptation.
- Added a built-in Apple Container command adapter and shared live Apple
  Container/Docker/Podman integration coverage that runs an image-backed CloudShell
  container app, reaches its loopback-published HTTP endpoint, reads logs,
  inspects state, stops the app, and verifies container/network cleanup.
  Decision:
  [ADR-20260813-001](ADR.md#adr-20260813-001).
- Added an owner-scoped typed `IContainerHostRuntime` boundary for network
  lifecycle, container lifecycle/specification, execution, logs, inspection,
  labels, mounts, published ports, and provider-reported network attachments.
  Docker/Podman-compatible and Apple inspection JSON normalize into the same
  runtime observation. Decision:
  [ADR-20260813-003](ADR.md#adr-20260813-003).
- Extended live Docker, Podman, and Apple Container acceptance coverage with a second
  isolated probe container that reaches the CloudShell app through its
  provider-reported private IPv4 endpoint, proving container-to-container
  communication without relying on common DNS behavior.

#### Changed

- The foreground CLI launcher now keeps the YAML project directory as the
  development host content root while explicitly using the bundled host's
  published `wwwroot`, ensuring the CloudShell UI serves its CSS and JavaScript
  assets when started from an installed tool package.
- Package verification now includes the CLI tool package and checks that the
  installed command runs and contains its development-host payload. Local host
  runtime `Data` files are explicitly excluded from publish output.
- Resource graph non-blocking snapshot tests now execute their synchronous
  probes on dedicated threads, avoiding false Linux CI timeouts caused by
  thread-pool scheduling pressure.
- Unlisted the incomplete `0.1.0-preview.1` package set from NuGet.org search;
  previews now publish to MyGet while NuGet.org publication requires a stable
  `x.y.z` version.
- Published CoreShell projects use the `CloudShell.CoreShell*` NuGet package
  ID prefix. Project names, assembly names, namespaces, and public APIs remain
  unchanged; the prefix avoids NuGet.org's similarity conflict with the
  existing `Core.Shell` package.
- Container-host command planning now resolves explicit Docker and Podman
  adapters. Provider-native and unknown host kinds return an actionable
  missing-adapter diagnostic instead of silently executing Docker commands.
- Clarified the networking responsibility boundary: CloudShell owns scoped
  runtime networks, requested loopback publication, endpoint discovery,
  routing reconciliation, diagnostics, and cleanup; administrators own
  privileged host DNS, packet-filter, firewall, and external route policy.
  Decision: [ADR-20260813-002](ADR.md#adr-20260813-002).
- Container-app runtime configuration now permits an empty project path for
  prebuilt image-backed applications, avoiding an unnecessary local project
  materialization requirement.
- Container replica log and materialized-slot providers now consume typed
  container-host operations instead of constructing Docker inspection/log
  commands directly. Container-app replicas carry a stable CloudShell owner
  label for owner-scoped inspection and future cleanup migration.

### 2026-08-08

#### Added

- Added Control Plane-owned multi-source log sessions with stable source-
  addressed entries, chronological bounded reads, bounded live fan-in, and
  deterministic disposal of provider source sessions. The Control Plane API
  and remote client expose the same session through snapshot and NDJSON stream
  routes. Decision: [ADR-20260808-001](ADR.md#adr-20260808-001).
- Added an opt-in built-in file log provider for explicitly declared UTF-8
  sources. It provides bounded recent reads and live append follow through the
  existing session API, handles incomplete lines and file
  truncation/replacement, parses JSON console records, and enforces host-
  configured root allowlists with symlink/reparse traversal protection.

#### Changed

- Combined shared and resource-scoped log views now follow all selected
  stream-capable sources through one `ILogManager` session while retaining
  non-streaming sources in the initial history window, providing the unified
  all-resource console-log workflow expected from the local-development
  experience.
- Consolidated all log consumers, providers, UI paths, and HTTP access around
  `ILogSession`. Single-source reads now use one-source sessions; the legacy
  direct manager/provider methods and source-specific entry/stream routes were
  removed. The Control Plane coordinates authorized, bounded access while log
  recording, storage, retention, and tail mechanics remain provider-owned.
- Project-backed application log sessions now follow their provider-owned
  bounded output buffers until cancellation instead of ending after the
  initial snapshot. The Project Reference sample declares its JSON console
  format so unified views render structured messages and fields instead of raw
  JSON. Sources without a real live-follow implementation no longer advertise
  streaming capability.
- Normal stream cancellation during pause, navigation, browser disconnect, or
  host shutdown no longer surfaces as a log-provider failure in the UI.

### 2026-07-27

#### Changed

- Added a Device Registry proposal for operator-initiated device registration,
  shared reconciliation across enrollment and future registration providers,
  stable external identifier bindings, independent registration, assurance,
  administrative, and presence state, and deferred provider-backed device
  update, deployment, flashing, and recovery capabilities.

### 2026-07-25

#### Changed

- Added a keyboard-accessible skip link and focusable main landmark so users
  can bypass repeated shell navigation.
- Added a shared high-visibility focus indicator for keyboard-focused native,
  Fluent, and custom interactive controls.
- Honored reduced-motion preferences by suppressing decorative transitions,
  repeated animation, and smooth scrolling throughout the shell.
- Added explicit accessible names to icon-only theme, lifecycle, log, and
  resource overflow controls, including resource context for action menus.
- Added notification-popover expanded state, dialog labeling, initial keyboard
  focus, Escape dismissal, and focus return to its trigger.
- Added fast accessibility contract tests for shell landmarks, compact-drawer
  focus containment, focus indicators, reduced motion, notification semantics,
  and icon-only action names.
- Replaced the tall grouped resource-detail tab list with a compact grouped
  section selector on narrow layouts, keeping the selected view visible while
  avoiding nearly a full viewport of navigation before page content.
- Enlarged compact resource lifecycle, overflow, detail, and blade controls to
  consistent touch targets while retaining explicit labels for destructive and
  contextual commands.
- Enlarged compact shell navigation, language, theme, notification, and
  settings controls to consistent touch targets while preserving desktop
  toolbar density.

#### Fixed

- Contained keyboard focus within the open compact navigation drawer, exposed
  modal navigation semantics, and made background shell content inert until
  the drawer closes.
- Fixed compact navigation keyboard behavior so Escape dismisses an open
  drawer and returns focus to its menu toggle.
- Fixed Resource Graph and Environment Map teardown so circuit disconnects
  during navigation or host shutdown do not surface expected JavaScript
  disconnection or disposed-object exceptions.

### 2026-07-22

#### Changed

- Compacted the Resource Manager inventory toolbar and resource rows so search,
  filters, status, endpoints, and actions remain visible with less vertical
  overhead while preserving accessible filter labels.
- Added console-style log line numbers and compact source and severity badges so
  mixed-resource streams are easier to scan without opening entry details.
- Added consistent resource-class color accents to shared resource icons so
  workloads, services, infrastructure, and configuration resources are easier
  to distinguish across inventory, detail, health, and graph views.
- Unified log, trace, and metric explorer headers into compact toolbar surfaces
  so source context and filtering controls occupy the same visual plane.
- Added proportional duration meters to recent trace rows so latency outliers
  stand out before opening the detailed trace waterfall.
- Added a shared Table/Graph view switch to Resource Manager so inventory and
  dependency graph pages present themselves as two views of the same resource
  scope.
- Added deterministic per-source colors to log badges so merged resource
  streams remain visually distinguishable across refreshes.
- Compacted the resource graph summary and topology options into a single
  toolbar strip, leaving more viewport space for the dependency canvas.
- Added narrow-shell layouts for the inventory view switch, resource filters,
  graph options, telemetry headers, and trace duration meters so the denser
  presentation remains usable without clipped controls.
- Refined Resource Manager pagination into a compact status bar that keeps the
  visible resource range and page-size control separate from page navigation.

#### Fixed

- Fixed narrow shell layouts by connecting the shell toggle to Fluent UI
  Blazor's collapsible `FluentNavMenu` contract and initially collapsing below
  the mobile breakpoint without overwriting the user's stored desktop
  navigation preference; mobile expand/collapse changes remain session-local.
- Fixed compact navigation so choosing a menu destination closes the mobile
  menu while leaving the desktop navigation state unchanged.
- Compacted familiar mobile toolbar actions such as refresh, settings, and
  inventory view switching to icons while retaining labels for assistive
  technology, pointer tooltips, and the full desktop presentation.
- Reflowed the Resource Manager inventory into labeled mobile cards so state,
  health, endpoints, and row actions remain reachable without horizontal
  scrolling; the desktop resource grid remains unchanged.
- Changed expanded compact navigation into an overlay drawer with a dismissible
  backdrop so opening the menu no longer squeezes or clips the active page, and
  restored pointer cursors for navigational menu items.
- Aligned shell and page compaction on a rem-based breakpoint so browser zoom
  and larger default text scale navigation, toolbars, forms, and resource cards
  together instead of retaining a disproportionately wide desktop sidebar.
- Fixed expanded navigation labels wrapping below their icons by aligning shell
  selectors with FluentNavLink's rendered item, positioning, and content
  regions; hover, active, and collapsed icon-rail states use the same structure.
- Fixed phone-width log exploration so source controls stack without overlap
  and log entries place messages on a second line instead of forcing them
  off-canvas behind a wide console row.

Entries are grouped by the date their first bullet line was introduced, based
on `git blame --follow`, and then by the broad type of change.

### 2026-07-18

#### Fixed

- Fixed local Docker container-app capability signaling so unsupported
  `ClientIp` affinity disables start, restart, image update, and replica update
  before dispatch with the provider-readiness reason while preserving stop for
  cleanup.
- Fixed local Docker container-app routing reconciliation so unsupported
  `ClientIp` session affinity returns a stable provider diagnostic instead of
  silently emitting non-sticky Traefik configuration.
- Fixed CLI and launcher template imports so they resolve authored attribute
  paths through the target Control Plane's code-first schema catalog, preserving
  canonical capability attribute IDs such as environment variables during
  apply.
- Fixed container-app stop so replica reconciliation is suppressed during
  provider shutdown and queued replica-slot repairs are cleared after a
  successful stop, preventing stopped apps from being repaired back to running.
- Fixed Resource Manager environment variable editing so resources with the
  `environment.variables` capability expose the editor even when no variables
  exist yet, and environment variables are authored/exported through the
  root-level `environmentVariables` template field.
- Fixed built-in application Resource Manager tabs so provider-specific
  read-only Environment views do not suppress the generic environment-variable
  editor for resources that advertise the `environment.variables` capability.
- Fixed C# launcher template serialization so provider-registered capability
  attribute paths are used when emitting resource templates, preserving
  root-level `environmentVariables` output for environment-variable-capable
  resources.
- Fixed ReplicatedContainerHealth Resource Manager reads after starting a
  replicated container app so hidden runtime-replica projection no longer
  blocks on an in-flight resource graph refresh.
- Fixed ReplicatedContainerHealth Resource Manager detail routes so graph-backed
  resource providers use available snapshots during graph refresh and local
  Docker runtime replica projection uses cached observed status instead of
  probing Docker during ordinary UI resource enumeration.
- Fixed inline Resource Manager log tabs so resource-scoped log sources render
  a default stream selection immediately instead of showing an empty
  "No log selected" state while the first log read is still loading.
- Fixed generated Resource Manager Overview log rows so resources with multiple
  log sources use the parent page's scoped log list and open the Logs tab
  default instead of forcing the first catalog source.
- Improved the container-app Scale and replicas page so replica and routing
  controls use stable responsive form layout and avoid cramped session-affinity
  fields.
- Improved Resource Manager header action buttons so icon-only lifecycle
  commands include hidden descriptive text for assistive technology while
  preserving the compact visual layout.
- Improved shared application Configuration pages so known capabilities and
  resource operations render user-facing labels instead of internal IDs.
- Improved generated Resource Manager Overview and shared Configuration pages
  so resource classes and health-check capabilities use display labels.
- Improved shared application Configuration pages so startup dependency links
  stay with the main configuration summary while identifiers and provider
  behavior move into a troubleshooting area.
- Improved generated Resource Manager Identity pages so default resource
  identity references do not repeat the resource name in provisioning rows.
- Improved shared application Environment pages so environment variables show
  their runtime purpose, such as service connection or telemetry.
- Simplified SQL Server database pages so database rows show provisioning intent
  instead of low-value source and verification columns.
- Fixed Secrets Vault secret and certificate editors so existing values use a
  fixed mask instead of a placeholder derived from stored value length.
- Moved RabbitMQ Broker pages away from showing raw resource identifiers in the
  primary broker details.
- Cleaned up Usage pages so overview content is summary/chart-first, detailed
  metric/sample tables are secondary drill-down content, and sample metadata
  details use readable labels.
- Removed raw resource IDs from primary Resource Manager essentials sections;
  stable identifiers remain in troubleshooting/configuration views.

#### Changed

- Moved Resource Manager action-control enablement, progress labels, read-only
  explanations, and provider-readiness reasons behind one tested presentation
  policy shared by resource list/detail surfaces and inline/overflow actions.
- Removed the obsolete generated Overview action-dispatch path so resource
  actions, confirmation, progress, and procedure feedback remain owned by the
  resource detail page instead of a hidden second implementation.
- Revalidated Resource Manager action capability, ownership, read-only, and
  in-flight state when actions are requested and after confirmation, preventing
  stale UI events from dispatching unavailable or duplicate operations.
- Revalidated Resource Manager delete ownership, visibility, provider
  capability, and read-only state before confirmation and dispatch, with stable
  reasons when a stale delete request is rejected.
- Revalidated Resource Manager apply-handler availability, provider management
  capability, read-only mode, and in-flight state before applying resource
  changes, preventing stale or duplicate apply dispatch.
- Added per-resource delete progress tracking to Resource Manager and included
  in-flight deletion in the shared delete policy, preventing repeated stale
  confirmation events from dispatching duplicate deletes.
- Moved generated resource-view selection and provider-tab replacement out of
  the Resource Manager page into a tested Resource Manager tab resolver, while
  keeping CoreShell limited to generic tab layout and route presentation.
- Moved generated resource-view component parameter projection behind the same
  Resource Manager boundary and limited provider-contributed replacement views
  to the documented resource ID context.
- Moved resource-view path, legacy query, selection, and missing-view policy
  into a tested Resource Manager resolver instead of keeping it in the resource
  page component.
- Moved combined resource-detail route compatibility parsing out of the page
  component and covered encoded canonical view suffixes and hierarchical
  resource IDs with focused tests.
- Rejected ambiguous Resource Manager tab route segments during extension
  registration, including custom tabs that collide with predefined view
  identifiers, and normalized container-app Storage to the predefined view ID.
- Included exported resource type metadata with resource template exports so
  API and split-hosting clients can serialize templates with authored
  attribute paths instead of fallback attribute groups.
- Introduced a Resource Definition schema catalog for template serialization
  so resource class definitions, resource type definitions, and capability
  attribute schemas are resolved together, and ambiguous authored attribute
  paths now fail during import instead of being guessed.
- Extended resource template export results with class definitions and
  capability attribute schemas so remote clients can rebuild schema-aware
  serializer options without loading provider implementations.
- Added a stable Resource Definition schema projection for generated launcher
  builder APIs and made template attribute serialization order deterministic by
  authored document path.
- Added an opt-in Resource Definition schema validator that checks definitions
  against the in-memory class/type/capability schema catalog, reports unknown
  attributes and ad hoc instance capabilities, and preserves code-first
  schemas as the source of truth for future builder generation.
- Extended attribute schemas with declarative shape facets for semantic
  formats, allowed values, closed complex objects, and typed additional
  properties without adding provider-specific serialization adapters.
- Stabilized Resource Manager tab projection so generated resource details
  order semantic groups and provider-owned tabs consistently across resources.
- Aligned generated Resource Manager Management-tab ordering with the projected
  tab layout so health/readiness views stay ahead of lower-frequency identity,
  access-control, and activity views.

### 2026-07-17

#### Changed

- Updated sample smoke assertions to follow current Resource Manager labels
  for package upload, resource diagnostics, replica entries, and provider
  resource registration.
- Clarified the common Usage page recent-samples table so sample metadata is
  presented as details instead of raw attributes.
- Clarified the Environment summary metric for replica reconciliation so open
  issues are presented as replica issues instead of replica-position issues.
- Clarified container-app Scale and replicas labels so the replica summary and
  table use replica-entry wording instead of position terminology.
- Clarified generated Health, Recovery, and volume consumer views so absent
  checks, recovery operations, and volume-only dependencies use configured
  resource wording.
- Clarified built-in provider resource type descriptions so Resource Manager
  navigation describes managed resources instead of declared resources.
- Clarified application endpoint actions, storage dependency rows, and
  RabbitMQ endpoint labels so missing or fallback endpoint state uses
  configured-state wording.
- Clarified SQL Server database summaries and source labels so configured
  database resources do not surface declaration terminology.
- Clarified Event Broker protocol summaries and stream connection errors so
  endpoint availability uses configured-state wording instead of declaration
  terminology.
- Clarified shared application Configuration and Environment tab summaries so
  environment variables, service discovery, and startup dependencies use
  configured-state wording instead of declaration terminology.
- Clarified the shared application Storage tab so mounted storage summaries use
  configured storage wording instead of resource-definition terminology.
- Clarified RabbitMQ topology and dashboard queue metadata so broker-reported
  state and type values use display labels where CloudShell recognizes them.
- Clarified DNS zone overview metadata so exposure, provider, and mapping
  status use display labels instead of raw stored values.
- Clarified network detail views so network kind uses display labels instead
  of raw attribute values.
- Clarified the shared application Environment tab so environment variable
  sources use display labels instead of raw stored values.
- Clarified generated identity views so identity binding kinds use display
  labels instead of raw enum values.
- Clarified RabbitMQ broker and SQL database provider views so state,
  exposure, and database source values use display labels instead of raw
  stored values.
- Clarified the Resource Manager detail blade so resource source, management,
  and visibility use display labels instead of raw enum values.
- Clarified the application configuration provider view so resource state,
  source, management, visibility, class, and graph membership use display
  labels instead of raw enum values.
- Clarified the application package editor summary so source kind and package
  update status use display labels instead of raw stored values.
- Clarified DNS and name-mapping views so routing status no longer appears as
  materialization status in Resource Manager.
- Hid the resource detail Endpoints section when a selected resource has no
  endpoint entries to show.
- Clarified the application package editor so visible labels and validation
  messages use package wording instead of artifact terminology.
- Clarified built-in provider UI descriptions so uploaded application
  packages are not described as artifacts.
- Clarified the Resource Templates page so descriptions and diagnostics avoid
  raw resource-definition type names.
- Clarified provider registration empty states so resource creation guidance
  uses user-facing wording instead of resource-model terminology.
- Clarified the Usage extension description so trend estimates are described
  as forecasts instead of projections.
- Clarified container-app deployment and monitoring summary labels so running
  replica counts do not expose materialization terminology.
- Clarified the Telemetry extension description so extension-provided telemetry
  uses source-oriented wording instead of artifact wording.
- Clarified Logs and Telemetry navigation copy so extension-provided logs are
  described as log sources instead of artifacts.
- Clarified Environment map summary counts so routing and topology entries are
  described as relationships instead of artifacts.
- Clarified container-app scaling status labels so running replicas and
  reconciled slots do not expose materialization terminology.
- Clarified Resource Manager usage views so trend estimates are described as
  forecasts instead of projections.
- Gave Usage shell and resource-view entries a distinct icon so they no longer
  visually collide with Telemetry.
- Clarified the common Usage page heading and trend-stat labels so it reads as
  a Resource Manager workspace instead of a raw statistics table.
- Clarified container-app Monitoring fallback labels so missing replica metrics
  and snapshot status read as user-facing state.
- Clarified container-app Scale and replicas summary labels so the page avoids
  raw resource type IDs and slot terminology in the top summary.
- Clarified container-app deployment event metadata so the timeline shows
  severity instead of raw event type IDs.
- Clarified the shared application Configuration tab so known built-in
  resource types use display labels instead of raw type IDs.
- Clarified storage volume overview and volume-list labels so consumer rows
  and volume metadata avoid raw resource type IDs.
- Clarified the container-app Monitoring header so provider snapshot status
  values use the same display labels as replica monitoring rows.
- Clarified shared storage mount status labels so application storage and
  volume views use display labels instead of lowercase runtime values.
- Clarified the container-app Deployment summary so status and capacity text
  reads as deployment state instead of replica-slot internals.
- Clarified the container-app Scale and replicas view so visible labels use
  replica positions and reconciliation wording instead of slot internals.
- Clarified the container-app Revisions page so inferred revision fallbacks
  describe running replicas and revision IDs without resource-model wording.
- Clarified the Environment dashboard replica group and reconciliation labels
  so they use requested/running replica language instead of slot internals.
- Clarified environment-variable reference fallbacks so missing configuration
  or secrets resources are labeled as missing resources.
- Clarified the Resource Manager Essentials type field so it uses the resource
  type display name instead of the raw type ID.
- Clarified Resource Manager settings copy so hidden system-managed resource
  permissions are described without runtime-resource terminology.
- Clarified resource Activity event metadata so event rows show user-facing
  event groups instead of raw event type IDs.
- Clarified application package editor empty revision labels so missing
  package selections use display labels.
- Clarified container-app Deployment replica summary fallbacks so disabled
  replica fields use display labels.
- Clarified shared endpoint and resource fallback labels so empty values use
  display labels instead of lowercase sentinel text.
- Clarified Resource Manager inventory-visibility settings so
  system-managed resources are not described as runtime resources.
- Clarified the resource Activity event-type filter placeholder so it avoids
  raw/exact event-type wording.
- Clarified generated resource overview Essentials so the Type field uses the
  resource type display name when available.
- Clarified application package editor summary labels so package source and
  update state are described without source-kind wording.
- Clarified container-app Revisions fallback labels so missing revision data
  does not use runtime-revision wording.
- Clarified Environment dashboard revision columns so deployment and replica
  tables use app-revision wording instead of runtime-revision wording.
- Improved Log Explorer read and streaming failures so the UI shows stable
  recovery guidance while logging original exceptions for diagnostics.
- Improved the Event Broker streams view so cancelled refreshes do not surface
  as broker read failures.
- Clarified Environment page revision and runtime-map fallbacks so missing
  deployment metadata displays as unavailable instead of not projected.
- Clarified Resource Manager visibility settings so hidden runtime resources
  are described as system-managed resources instead of runtime-managed
  artifacts.
- Clarified deployment activity and environment graph labels so replicas and
  topology providers use running/provides wording instead of materialization
  terminology.
- Clarified storage mount diagnostics so Resource Manager warns about inactive
  mounts without exposing materialization terminology.
- Clarified the resource detail fallback message so missing resource
  selections no longer refer to projected details.
- Improved Resource Manager readiness and routing diagnostics so referenced
  resources use the shared qualified-label format, preserving readable display
  names while keeping scoped resource names visible when they differ.
- Improved DNS zone overview name-mapping rows so target and provider
  resources use the same qualified-label format as generated diagnostics.
- Improved DNS/name-mapping authoring selectors so zone, target, and
  publishing-provider choices use qualified labels and remain distinguishable
  when display names differ from resource names.
- Improved load-balancer route authoring selectors and generated route names
  so container-host and target-resource references use qualified labels.
- Improved load-balancer certificate selection in register/update flows so
  secrets-vault references use Resource Manager display labels.
- Documented the accepted local-development MVP bridges across supported
  sample READMEs and updated the seam audit for host virtual networking and
  load-balancer routing.
- Improved generated Resource Manager overview relationships so application
  topology dependencies and typed references show their app role, such as
  configuration service, secrets vault, storage provider, or exposure
  resource.
- Improved local Docker container-app materialization diagnostics so timed
  out, unavailable, and failed build/publish commands include the command
  context before Resource Manager adds the runtime operation and resource.
- Improved Resource Manager storage, volume, configuration-store, and
  secrets-vault selectors and summaries so referenced resources use qualified
  labels when display names differ from resource names.
- Added provider-backed volume usage previews to storage-owned volume lists
  and volume overview pages, matching the existing application storage view.
- Improved DNS/name-mapping Resource Manager metadata so local host-name
  publisher runtime details show the hosts-file target and resolver-refresh
  status in list views.
- Improved Resource Manager volume monitoring so provider-backed usage metrics
  warn when a volume reaches or exceeds its configured max size.
- Improved the application Storage tab so volume links and sorting use
  qualified resource labels when display names differ from resource names.
- Improved the shared application Environment tab so JavaScript, Java, Go,
  Python, ASP.NET Core, and container-app environment-variable attributes are
  shown from provider-specific or flattened resource model projections.
- Improved Resource Manager application exposure actions so target summaries
  and load-balancer selection use qualified resource labels.
- Improved Device Registry enrollment policy summaries so permission grants
  and trusted certificate references use Resource Manager display labels when
  related resources are available.
- Improved Device Registry device details so enrolled identity resources link
  to their Resource Manager resource and use qualified display labels.
- Improved container-app deployment, monitoring, revision, and scaling views
  so materialized replica links and ordering use qualified resource labels.
- Improved the SQL Server Databases tab so projected database rows link to
  their Resource Manager details while preserving visible resource IDs.
- Improved the shared application Environment tab so configuration and secret
  references use readable Resource Manager labels and link to their referenced
  resources when available.
- Improved the environment dashboard so deployment, replica-group, deployment
  projection, and replica-slot tables use qualified resource labels
  consistently.
- Improved the environment dashboard active replica-group table so rows sort
  by the same source-resource display labels shown in the table.
- Improved the environment dashboard replica-slot reconciliation table so rows
  sort by visible resource label, slot ordinal, and status instead of store
  enumeration order.
- Removed the Environment dashboard model-note panel so the page stays focused
  on operational environment state instead of internal future-design context.
- Clarified the Resource Manager database access-control notice so it gives the
  user the reconcile action to take without exposing internal future-work
  wording.
- Clarified the RabbitMQ broker management panel so credential guidance is
  security-focused and points users to CloudShell grants and access
  reconciliation.
- Clarified the Resource Manager RabbitMQ access-control notice so it matches
  the broker page guidance and avoids implementation wording.
- Clarified the SQL Server databases tab so loading, empty, summary, and
  verification text describes attached databases instead of resource projection
  internals.
- Improved the Event Broker streams tab so stream read failures show stable,
  actionable guidance instead of raw runtime exception text.
- Clarified Configuration Store and Secrets Vault management tabs so user-facing
  empty states, summaries, and unavailable messages describe settings, secrets,
  and certificates without runtime-manager terminology.
- Improved Device Registry device views so unavailable and mutation failure
  messages use user-facing management and recovery guidance instead of runtime
  manager or raw exception wording.
- Improved Container Application deployment and scaling views so update
  failures show stable recovery guidance and readiness copy avoids internal
  runtime-materialization wording.
- Clarified Container Application deployment, revision, monitoring, and scaling
  copy so user-facing labels describe running replicas and deployment state
  instead of materialization/projection internals.
- Simplified the shared application Configuration tab so it summarizes
  user-facing configuration and diagnostics without exposing raw attribute
  tables or duplicating endpoint details from the Endpoints tab.
- Clarified the RabbitMQ broker page so endpoint, management, and reconcile
  access copy describes configured broker behavior instead of projection
  internals.
- Clarified application storage mount summaries and shared mount status labels
  so users see configured and active storage state instead of runtime
  materialization wording.
- Improved Secrets Vault certificate generation errors so the UI shows stable
  recovery guidance instead of raw cryptography exception messages.
- Improved the shared application Environment tab so unreadable environment
  variable definitions are labeled as unreadable instead of raw resource data.
- Clarified the Resource Manager Environment page so deployment, revision, and
  replica-slot summaries describe observed running state instead of projection
  and materialization internals.
- Improved application artifact create, restore, update, and validation
  failure messages so the Resource Manager UI shows recovery guidance instead
  of raw exception text.
- Improved Resource Manager resource apply, restart, delete, and action
  failures so the detail page shows stable recovery guidance while logging the
  original exception for diagnostics.
- Improved generated Resource Manager identity views so identity update,
  provisioning, and provisioning-status failures show stable recovery guidance
  while logging the original exception for diagnostics.
- Improved Resources list delete and action failure messages so inventory
  operations show stable recovery guidance while logging the original
  exception for diagnostics.
- Improved generated Resource Manager access-control views so grant and revoke
  failures show stable recovery guidance while logging the original exception
  for diagnostics.
- Improved Resource Template export and apply failures so the templates page
  shows stable recovery guidance while logging the original exception for
  diagnostics.
- Improved generated Resource Manager overview views so resource action
  failures show stable recovery guidance and telemetry summaries avoid
  projection terminology.
- Clarified the Health page empty state so it describes resources exposing
  health checks instead of projected resources advertising checks.
- Updated Storage resource volume consumers to sort by the same qualified
  resource labels shown in Resource Manager.
- Improved the shared application Configuration tab so startup dependencies
  resolve to linked, qualified Resource Manager labels when available.
- Fixed Resource Template UI export/import to use registered resource type
  attribute paths, preventing container app exports from reintroducing the old
  `container:` wrapper for `image`, `replicas`, and routing fields.
- Improved the Health dashboard so resource rows, history cards, activity
  links, and ordering use qualified Resource Manager labels consistently.
- Improved the Resources page dependency lists and lifecycle confirmation
  messages so they sort and describe related resources with Resource Manager
  display labels instead of raw resource names.
- Improved the Resources page inbound exposure sections so network mappings
  and load-balancer routes sort related resources by the same Resource Manager
  display labels shown in the UI.
- Improved generated Overview and Endpoints exposure sections so dependency
  graph nodes, network mappings, and load balancer routes order related
  resources by Resource Manager display labels.
- Updated the MVP roadmap and sample seam audit so Application Topology is
  tracked as an accepted local-development MVP bridge instead of an active
  fix-now blocker after the app-context diagnostics and explanations landed.
- Updated the MVP sample seam audit baseline after the broad
  `CloudShell.Sample.Tests` run passed with 122 tests, including the Bun
  JavaScript app sample.

### 2026-07-16

#### Changed

- Changed container app resource definition authoring so image, registry,
  build, Dockerfile, and replica fields serialize at the resource root while
  preserving provider-owned `container.*` canonical attribute IDs.
- Changed schema-aware resource template authoring so endpoint request
  attributes serialize as the resource-level `endpoints` field instead of
  project- or container-grouped endpoint request fields.
- Improved resource action capability and unsupported-action errors so
  resources whose providers do not implement procedure execution report the
  provider name, action display name, and resource label before dispatch.
- Improved local Docker container app runtime failure diagnostics so lifecycle,
  image, replica, and orchestrator paths include the runtime operation and
  target resource while preserving provider error details.
- Changed graph-backed container app lifecycle, image apply, and replica apply
  actions to project missing runtime-handler readiness before dispatch while
  keeping direct provider execution aligned on the runtime-unavailable
  diagnostic.
- Projected local Docker container app replica network aliases onto
  runtime-managed replica resources so load-balancer routing and diagnostics
  can use the same stable backend identity the runtime applies to containers.
- Improved local Docker container app replica monitoring fallback messages so
  missing or unreadable Docker stats include the runtime replica and backing
  container context.
- Improved endpoint-mapping reconciliation so provider-returned error signals
  become graph operation diagnostics or Resource Manager procedure signals
  instead of being counted as successful provisioned mappings.
- Improved graph-backed Traefik load-balancer apply diagnostics so unresolved
  route targets return provider-execution error diagnostics instead of escaping
  the execution handler as exceptions.
- Changed graph-backed load-balancer apply to fail with a provider-execution
  diagnostic when no configuration applier is registered instead of reporting
  a silent no-op success.
- Changed graph-backed load-balancer apply readiness so the projected
  operation is unavailable with the same missing configuration-applier reason
  before dispatch when no provider package is registered.
- Changed graph-backed DNS/name-mapping reconciliation to fail closed when no
  reconciler is registered, and to project the same missing-reconciler reason
  as the operation unavailable reason before dispatch.
- Changed graph-backed endpoint-mapping reconciliation to fail closed for
  network, virtual-network, local host-network, and macOS host-network
  resources when no reconciler is registered, and to project the same
  missing-reconciler reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed volume provisioning to fail closed for
  `cloudshell.volume` and the older `storage.volume` local-volume type when no
  provisioner is registered, and to project the same missing-provisioner reason
  as the operation unavailable reason before dispatch.
- Changed graph-backed SQL Server access reconciliation to fail closed when no
  access reconciler is registered, and to project the same missing-reconciler
  reason as the operation unavailable reason before dispatch.
- Changed graph-backed RabbitMQ access reconciliation to fail closed when no
  access reconciler is registered, and to project the same missing-reconciler
  reason as the operation unavailable reason before dispatch.
- Changed graph-backed identity provisioning setup to fail closed when no
  setup handler is registered, and to project the same missing-handler reason
  as the operation unavailable reason before dispatch.
- Changed graph-backed service reconciliation to fail closed when no service
  reconciler is registered, and to project the same missing-reconciler reason
  as the operation unavailable reason before dispatch.
- Changed graph-backed storage inspection to fail closed when no storage
  inspector is registered, and to project the same missing-inspector reason as
  the operation unavailable reason before dispatch.
- Changed graph-backed Configuration Store inspection to fail closed when no
  Configuration Store inspector is registered, and to project the same
  missing-inspector reason as the operation unavailable reason before dispatch.
- Changed graph-backed Secrets Vault inspection to fail closed when no Secrets
  Vault inspector is registered, and to project the same missing-inspector
  reason as the operation unavailable reason before dispatch.
- Changed graph-backed Host Configuration Source inspection to fail closed
  when no host configuration source inspector is registered, and to project
  the same missing-inspector reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed Docker Host inspection to fail closed when no Docker
  Host inspector is registered, and to project the same missing-inspector
  reason as the operation unavailable reason before dispatch.
- Changed graph-backed Container Host inspection to fail closed when no
  Container Host inspector is registered, and to project the same
  missing-inspector reason as the operation unavailable reason before dispatch.
- Changed graph-backed SQL database ensure-created to fail closed when no SQL
  database creation handler is registered, and to project the same
  missing-handler reason as the operation unavailable reason before dispatch.
- Changed graph-backed executable application Start to fail closed when no
  executable application runtime controller is registered, and to project the
  same missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed RabbitMQ lifecycle actions to fail closed when no
  RabbitMQ runtime handler is registered, and to project the same
  missing-handler reason as the operation unavailable reason before dispatch.
- Changed graph-backed SQL Server lifecycle actions to fail closed when no SQL
  Server runtime handler is registered, and to project the same
  missing-handler reason as the operation unavailable reason before dispatch.
- Changed graph-backed Event Broker lifecycle actions to fail closed when no
  Event Broker runtime controller is registered, and to project the same
  missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed Configuration Store lifecycle actions to fail closed
  when no Configuration Store runtime controller is registered, and to project
  the same missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed Secrets Vault lifecycle actions to fail closed when no
  Secrets Vault runtime controller is registered, and to project the same
  missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed Device Registry lifecycle actions to fail closed when
  no Device Registry runtime controller is registered, and to project the same
  missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed .NET app lifecycle actions to fail closed when no .NET
  app runtime controller is registered, and to project the same
  missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed JavaScript app lifecycle actions to fail closed when no
  JavaScript app runtime controller is registered, and to project the same
  missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed JavaScript app declarations and launcher parity output to use
  readable authored paths from resource attribute metadata, so canonical IDs
  such as `javascript-app:runtime` render as `runtime` and
  `javascript-app:project.path` renders as `project.path`.
- Added Bun support to JavaScript app declarations through a `WithBun()`
  builder shortcut that sets both `runtime` and `packageManager` to `bun`,
  with runtime command coverage for `bun run`.
- Added a Bun JavaScript app launcher sample that declares a Bun-backed
  `application.javascript-app` resource through `WithBun()`.
- Changed graph-backed Java app lifecycle actions to fail closed when no Java
  app runtime controller is registered, and to project the same
  missing-controller reason as the operation unavailable reason before
  dispatch.
- Changed graph-backed Go app lifecycle actions to fail closed when no Go app
  runtime controller is registered, and to project the same missing-controller
  reason as the operation unavailable reason before dispatch.
- Changed graph-backed Python app lifecycle actions to fail closed when no
  Python app runtime controller is registered, and to project the same
  missing-controller reason as the operation unavailable reason before
  dispatch.

### 2026-07-15

#### Changed

- Added the MVP sample seam audit and updated the roadmap to treat the broad
  `CloudShell.Sample.Tests` run as green after the local Docker host pass with
  115 passing tests.
- Improved DNS/name-mapping reconcile diagnostics so a missing target endpoint
  reports the target resource's available endpoint names.
- Improved DNS/name-mapping reconcile diagnostics so a missing publishing
  provider reports the requested provider and registered provider names.
- Improved network endpoint-mapping reconcile diagnostics so missing resources,
  missing endpoint names, missing mapper capabilities, and unmaterializable
  mappings report the projected resources, available endpoint names, available
  endpoint-mapper resources, or registered materializer count.
- Improved generated endpoint details so mapped addresses load related network
  and provider resources from their endpoint-network mapping metadata before
  rendering topology and provider labels.
- Changed name-mapping display links so mappings with an explicit missing
  target endpoint no longer fall back to the target resource's first endpoint
  when generating a reachable URL.
- Added a bounded local Docker container app image materialization command
  timeout so stuck `dotnet publish` or `docker build` work returns provider
  runtime diagnostics instead of leaving resource actions open-ended.
- Split sample smoke resource-action timeouts from host startup timeouts so
  Docker-backed container app starts can wait for first image materialization
  without relaxing normal sample readiness checks.
- Hardened SQL Server local Docker restart by waiting until Docker reports the
  old container removed before recreating it, with a longer removal timeout for
  slower Docker hosts.
- Changed local Docker container app `.NET SDK` image publishing to use a
  runtime-configurable container publish target and default the architecture to
  the current host architecture instead of always publishing `linux/x64`.
- Extended sample smoke JSON-backed resource action calls to use the longer
  resource-action timeout, covering container app image rollout and replica
  update paths.

### 2026-07-14

#### Changed

- Added the first provider execution boundary contract with assignment-shaped
  instruction requests, observed execution results, status values, capability
  IDs, and instruction type IDs so current in-process handlers can evolve
  toward future agent-backed execution without changing resource definitions.
- Added the in-process provider execution dispatcher and default runtime
  adapter registration so Control Plane code can target the provider execution
  port while runtime handlers still execute locally.
- Routed the Network endpoint-mapping reconcile operation through the provider
  execution dispatcher with a resource graph snapshot and in-process network
  execution handler, preserving existing reconciler diagnostics.
- Routed the DNS zone name-mapping reconcile operation through the provider
  execution dispatcher with the same snapshot-backed instruction pattern.
- Routed Local Volume provisioning through the provider execution dispatcher
  with a filesystem capability and in-process execution handler.
- Routed SQL Server access reconciliation through the provider execution
  dispatcher with an in-process execution handler.
- Routed RabbitMQ access reconciliation through the provider execution
  dispatcher with grant data carried in the instruction payload.
- Routed Virtual Network endpoint-mapping reconciliation through the provider
  execution dispatcher with a distinct virtual-network instruction.
- Documented the resource attribute schema direction: canonical attribute IDs
  stay separate from authored/projection paths, aliases, and display labels.
- Added optional authoring metadata to `ResourceAttributeDefinition` so
  attribute definitions can declare document paths, display names, and aliases
  separately from canonical attribute IDs.
- Added a schema-local resource attribute path resolver for mapping authored
  paths and aliases back to canonical `ResourceAttributeId` values.
- Added opt-in resource definition attribute-path canonicalization with
  diagnostics for ambiguous paths and duplicate inputs.
- Added composed attribute path resolution so resource schemas can include
  resource type/class attributes plus selected capability-owned attributes.
- Changed the provider execution dispatcher registration to singleton so
  singleton operation providers can resolve it under host service validation.
- Added capability attribute providers to ResourceDefinition resolution so
  selected capabilities can contribute behavior-specific attribute schemas,
  path canonicalization, and value validation.
- Preserved canonical attribute IDs as the disambiguation form when authored
  paths or aliases collide inside a composed resource schema.
- Added provider execution target metadata so instructions can stay implicit
  for local MVP use while remaining targetable for future agent dispatch.
- Routed Docker container lifecycle execution through the provider execution
  dispatcher with in-process handlers for start, stop, pause, restart, and
  unpause instructions.
- Routed SQL Server lifecycle execution through the provider execution
  dispatcher with in-process start, stop, and restart handlers.
- Routed RabbitMQ lifecycle execution through the provider execution dispatcher
  with in-process start, stop, and restart handlers.
- Routed local and macOS host-network endpoint-mapping reconciliation through
  the provider execution dispatcher.
- Routed Event Broker lifecycle execution through the provider execution
  dispatcher with in-process start, stop, and restart handlers.
- Routed Configuration Store lifecycle execution through the provider
  execution dispatcher with in-process start, stop, and restart handlers.
- Routed Secrets Vault lifecycle execution through the provider execution
  dispatcher with in-process start, stop, and restart handlers.
- Added in-memory provider execution observations so dispatcher results can be
  inspected by assignment id before durable agent assignment persistence exists.
- Added a resource-scoped provider execution request factory so assignment ids,
  idempotency keys, target metadata, snapshots, and payloads are composed
  consistently before dispatch.
- Migrated built-in provider operation dispatchers to the provider execution
  request factory so request identity and idempotency construction no longer
  drift across resource categories.
- Enforced provider execution result assignment correlation so handlers cannot
  report observations for a different assignment than the requested one.
- Added dispatcher-side provider execution request validation so malformed
  assignment, instruction, target, idempotency, generation, or capability data
  fails before handler resolution.
- Validated provider execution resource snapshots so dispatcher requests cannot
  pair a target resource id with mismatched target or graph snapshots.
- Routed Container Application lifecycle execution through the provider
  execution dispatcher with in-process start, stop, and restart handlers.
- Routed Container Application image and replica materialization through the
  provider execution dispatcher, including deployment reconciliation paths.
- Routed Container Application orchestrator routing reconciliation through the
  provider execution dispatcher with a typed routing payload.
- Clarified the naming boundary between resource-domain operations and
  provider execution instructions, and stopped modeling Container Application
  routing reconciliation as an internal resource operation.
- Routed Container Application orchestrator service prepare and routing
  teardown through provider execution instructions with a typed
  orchestrator-service payload.
- Routed Container Application orchestrator service-instance start and stop
  through provider execution instructions with a typed service-instance
  payload and action-kind validation.
- Documented provider execution payloads as typed provider-owned execution
  contracts, separate from resource definitions, resource operations, and
  future agent transport.
- Routed Load Balancer configuration apply through the provider execution
  dispatcher with an in-process configuration-apply handler.
- Routed CloudShell Volume provisioning through the provider execution
  dispatcher with an in-process storage provision handler.
- Routed Executable Application start through the provider execution
  dispatcher with an in-process process-start handler.
- Routed ASP.NET Core project lifecycle execution through the provider
  execution dispatcher with in-process start, stop, and restart handlers,
  keeping Application Topology's project resources on the MVP execution
  boundary.
- Routed JavaScript app lifecycle execution through the provider execution
  dispatcher with in-process start, stop, and restart handlers, keeping the
  JavaScript local-process sample on the same execution boundary.
- Routed Java app lifecycle execution through the provider execution
  dispatcher with in-process start, stop, and restart handlers, keeping the
  Java local-process sample on the same execution boundary.
- Routed Go app lifecycle execution through the provider execution dispatcher
  with in-process start, stop, and restart handlers, keeping the Go
  local-process sample on the same execution boundary.
- Routed Python app lifecycle execution through the provider execution
  dispatcher with in-process start, stop, and restart handlers, keeping the
  Python local-process sample on the same execution boundary.
- Routed Device Registry lifecycle execution through the provider execution
  dispatcher with in-process start, stop, and restart handlers, keeping the
  process-backed registry service on the same execution boundary.
- Routed Identity Provisioning setup through the provider execution dispatcher
  with an in-process setup handler and provider-specific execution capability.
- Routed SQL Database ensure-created execution through the provider execution
  dispatcher with graph-snapshot server resolution and an in-process creation
  handler.
- Routed Service reconcile execution through the provider execution dispatcher
  with an in-process service reconciliation handler.
- Routed Docker Host inspect execution through the provider execution
  dispatcher with an in-process runtime-observation handler.
- Routed Container Host inspect execution through the provider execution
  dispatcher with an in-process runtime-observation handler.
- Routed Storage inspect execution through the provider execution dispatcher
  with an in-process runtime-observation handler.
- Routed Host Configuration Source inspect execution through the provider
  execution dispatcher with an in-process runtime-observation handler.
- Routed Configuration Store inspect execution through the provider execution
  dispatcher with an in-process runtime-observation handler.
- Routed Secrets Vault inspect execution through the provider execution
  dispatcher with an in-process runtime-observation handler.
- Documented the future execution handler strategy by resource category,
  including generic execution capabilities, provider-specific adapters, and
  initial volume placement rules for host-bound versus shared storage.
- Added an architecture guard test that prevents resource operation providers
  from calling runtime execution seams directly instead of dispatching provider
  execution instructions.
- Hardened provider execution result projection so failed, degraded, or
  unavailable dispatcher results without diagnostics surface a stable
  resource-operation diagnostic.
- Changed provider execution handler resolution to run inside a dispatch scope
  so future execution handlers can depend on scoped graph services while
  singleton operation providers continue to target the dispatcher.
- Tightened SQL Database ensure-created operation provider construction so
  scoped server resolution stays inside the execution handler boundary.

### 2026-07-13

#### Changed

- Added the cross-platform support tracker and CI verification baseline for
  macOS, Linux, and Windows restore/build/non-integration test coverage.
- Started hardening CLI host-affecting behavior by making host-name mapping
  default path selection testable through an injectable platform descriptor.
- Added deterministic Java app build-command tests for Windows and Unix Maven
  wrapper selection without requiring those operating systems locally.
- Added deterministic JavaScript app command tests for Windows `npm.cmd` and
  Unix `npm` executable selection.
- Added deterministic Go app command tests for relative, Unix-rooted, and
  Windows-rooted binary path resolution.
- Changed .NET app process command construction to use discrete `dotnet`
  argument-list entries so project and assembly paths do not depend on
  platform-specific command-line quoting.
- Added deterministic CLI daemon start-info tests for Windows direct host
  launches and Unix detached shell launches without starting a Control Plane.
- Added executable app process command tests for executable paths with spaces
  and empty argument defaults.
- Changed the cross-platform verification workflow to run on `codex/**`
  development branches and check committed patch whitespace before restore,
  build, and test.
- Fixed the first Windows matrix failures by making Go app path-root detection
  depend on the injected command platform, using platform-qualified paths in
  path-sensitive command tests, and clearing SQLite pools before deleting
  persistence test databases.
- Added deterministic Python app command tests for the current `python3`
  default, explicit command overrides such as Windows `py`, script paths with
  spaces, and endpoint/environment precedence.
- Added a C# launcher smoke test that writes a YAML ResourceTemplate,
  deserializes the emitted file, and applies it to an in-memory Resource Model
  Control Plane path without relying on shell scripts.
- Added sample-level C# launcher template smoke coverage that runs lightweight
  AppHost projects in template mode and applies the emitted templates in
  memory without shell scripts or runtime startup.
- Split Docker-backed sample smoke coverage into an explicit Ubuntu Docker
  integration CI job with Docker daemon, Compose, and image-pull prerequisite
  checks before running the explicit `Category=DockerIntegration&DockerCi=true`
  smoke subset.
- Added a testable host OS descriptor for the macOS host networking provider so
  unsupported-platform behavior reports a stable unavailable reason on non-macOS
  hosts.
- Added a host tool resolver and resolver-cache refresh planner so local DNS
  cache refresh commands are selected by host OS and available tools before
  process invocation, with stable Linux missing-tool and unsupported-platform
  diagnostics.
- Expanded the cross-platform support tracker with the MVP support contract and
  the next host-runtime abstraction queue.
- Moved host tool availability into shared Resource Manager abstractions and
  added a shared container-host command platform for Docker-compatible provider
  runtimes.
- Routed local Docker container, SQL Server, and RabbitMQ Docker command
  runners through the shared command platform so Docker/Podman executable
  selection, environment setup, and missing-runtime diagnostics are
  deterministic before process invocation.
- Routed the local container-app process command runner through the shared
  container-host command platform for Docker-compatible commands and made
  missing Docker/Podman prerequisites report stable unavailable results and
  unknown runtime status.
- Added deterministic container-app runtime coverage for custom Docker/Podman
  executable metadata plus missing-runtime behavior in logs, monitoring, and
  replica-slot materialization.

### 2026-07-11

#### Changed

- Added `samples/CoreShell.FluentUiSample` as the CoreShell-only Fluent UI
  reference shell and future CoreShell testbed, with a sample extension module
  contributing navigation and dashboard content without depending on
  CloudShell Hosting, Resource Manager, or the Control Plane.
- Fixed the CoreShell Fluent UI sample startup path so it enables static web
  assets and prerenders the shell content before Blazor interactivity connects.
- Fixed the CoreShell Fluent UI sample chrome so it loads Fluent component
  scoped styles for the navigation menu and uses the supported anchor icon
  parameter for the Settings action.
- Added a shell notifications and toasts proposal covering CoreShell
  notification event/instance contracts, per-user notification instances,
  Control Plane-owned notification records, event-driven notification rules,
  and the future CloudShell notification API integration boundary.
- Added the minimal CoreShell notification UI contract with
  `ICoreShellNotificationService`, per-user notification instance records,
  change notifications, acknowledge/dismiss methods, and an empty default
  service registered by `CoreShell.Blazor`.
- Added the CoreShell Fluent UI sample notification reference surface with a
  sample in-memory notification provider, topbar notification center,
  toast-style status cards, and a simulated asynchronous create-resource
  action.
- Added optional CoreShell notification actions and notification-side toast
  behavior hints, with the sample rendering actions and loading indicators in
  both toasts and the notification center.
- Added `ICoreShellToastService` for transient toast-only signals that do not
  create notification instances, plus CoreShell Fluent UI sample coverage for
  linked/dismissible toast bodies and fallback notification body behavior.
- Added CoreShell notification producer contracts, notification/toast
  visibility and auto-dismiss data, default toast lifetime behavior, and
  reference sample coverage for returned item IDs that can update, dismiss, or
  replace long-running progress feedback.
- Added the first Control Plane-owned notification record and in-memory store
  contracts, plus resource-event observer projection that maps triggered
  resource events into per-recipient notification instances.
- Added the first Control Plane notification API and remote client surface for
  listing, creating, acknowledging, dismissing, and invoking custom actions on
  notification instances.
- Added a CloudShell UI notification adapter that maps Control Plane-owned
  notification records into CoreShell's UI-facing notification service and
  forwards in-process notification change signals.
- Added the first CloudShell notification UI surface for local development,
  with a topbar notification center and notification-backed toast cards over
  the in-memory Control Plane notification store.
- Changed notification-backed toasts so plain and terminal items age out by the
  normal toast lifetime while in-progress items remain visible until the
  backing operation leaves the in-progress state. Passive plain, progress, and
  completed facts no longer count as unread attention items.
- Changed CoreShell Fluent UI sample toast-only cleanup so plain toasts expire
  by their time-to-live while progress toasts stay visible until they leave the
  in-progress state.
- Added Control Plane notification coalescing for lifecycle resource events so
  start, stop, pause, and restart progress updates one correlated notification
  instead of producing separate notification rows for each resource event.
- Added Control Plane resource-create events and notification coalescing so
  resource creation starts as an in-progress notification and updates to
  succeeded or failed when provider creation completes.
- Added Control Plane image and replica update progress events with
  notification coalescing so resource update operations start as in-progress
  notifications and update to succeeded or failed after provider dispatch.
- Added Control Plane health/recovery notification coalescing so
  threshold-crossing liveness failures and recovery attempts update one
  operator notification while suppressing repeated internal recovery-signal
  failures that would otherwise produce noisy polling updates.
- Coalesced replica-management crash and repair progress into a distinct
  replica-repair notification while suppressing low-level slot observation and
  deferred-reconciliation events, keeping parent resource recovery separate
  from replica-slot repair.
- Added a successful replica restart event so container app notifications can
  show when a running-failure recovery attempt completed successfully.
- Added a provider-reported replica-slot materialization hook so local Docker
  container apps can repair a missing replica container without treating every
  provider-hidden runtime child as missing.
- Mapped CloudShell notification-backed toasts to CoreShell's normal
  time-to-live auto-dismiss behavior so passive startup and completed
  progress facts do not stay pinned as toasts.
- Added shared CoreShell notification-toast presentation selection so
  notification centers can stay compact without crowding active in-progress
  toasts out of the toast stack.
- Added shared CoreShell toast-only presentation selection so plain transient
  toasts expire by time-to-live, in-progress toasts stay visible while active,
  and `Never` auto-dismiss toasts remain until explicitly dismissed.
- Added CloudShell shell presentation for `ICoreShellToastService` toast-only
  signals in the same capped toast stack as notification-backed toasts.
- Added a reusable `InMemoryCoreShellToastService` and wired CloudShell UI to
  use it as the scoped default for transient toast-only shell feedback.
- Added the first CloudShell UI-local toast-only workflow: applying Resource
  Manager settings now shows a transient success toast without creating
  notification-center history.
- Fixed the Resource Manager settings toast so it appears after confirming
  changes instead of canceling pending changes, and added a transient
  toast-only confirmation for Resource Template export.
- Changed the reusable in-memory CoreShell toast service so publishing a toast
  with an existing ID replaces the current toast for that ID instead of
  stacking duplicate toast references.
- Gave the built-in Resource Manager settings and template export toast-only
  confirmations stable IDs so repeated UI-local confirmations replace the
  current toast instead of stacking duplicate cards.
- Aligned the CoreShell Fluent UI sample toast stack with CloudShell so
  notification-backed toasts take priority and toast-only items fill the
  remaining capped stack slots.
- Changed the reusable in-memory CoreShell toast service so a pinned
  in-progress toast returns to normal time-to-live auto-dismiss when it is
  updated to a terminal status without an explicit auto-dismiss override.
- Added canonical notification/toast scenario guidance for CloudShell,
  including Control Plane-owned notification-backed producers, UI-local
  toast-only cases, progress patterns, and current gaps.
- Projected generic deployment apply resource events into one correlated
  notification so apply progress, success, and failure update the same
  Control Plane-owned item.
- Added stable UI-local progress toasts for Resource Manager application
  artifact upload and validation.
- Added Control Plane notification production for resource template apply
  operations so accepted, successful, and rejected template applies update one
  correlated notification item.
- Routed resource template apply notifications to the resolved actor or local
  operator recipient while preserving the template-apply commit principal.
- Added standard `Open resource` and `View activity` actions to failed or
  needs-attention notifications for existing resource operations.
- Changed shell notification target actions so navigation-only actions
  acknowledge or dismiss locally before navigating instead of requiring a
  Control Plane action handler.
- Added resource actions to failed single-resource template apply notifications
  when the target resource exists and suppressed resource targets for rejected
  single-resource applies when the target resource does not exist.
- Distinguished Resource Manager application artifact apply notifications
  from generic resource template applies with an artifact-specific operation
  kind and template key.
- Added public notification action ID constants for standard resource
  navigation actions.
- Added public CloudShell notification template key constants for resource,
  deployment, recovery, repair, template apply, and artifact apply renderers.
- Added public CloudShell notification attribute-name and operation-kind
  constants for template renderer data.
- Coalesced start-driven deployment materialization progress into the
  lifecycle start notification so container app startup remains one
  in-progress toast until the resource reaches started or failed.
- Suppressed replica repair while a resource is starting, stopping, stopped,
  paused, or otherwise outside the running/degraded repair window so manual
  container app stops can converge without repair racing the shutdown.
- Cleared replica slot runtime state after successful resource stops so
  stopped container apps do not keep stale materialized-slot rows.
- Cleared recovery and replica slot runtime bookkeeping during host-scoped
  shutdown stops so local-dev restarts do not resurrect stale running replica
  state.
- Suppressed unhandled triggered resource events from notification projection
  so deployment/activity facts do not create extra generic startup toasts.
- Moved the Blazor `AddSection<TComponent>(...)` CoreShell section-builder
  helper from CloudShell Hosting into `CoreShell.Blazor` so common Blazor shell
  building blocks can be used by CoreShell apps without a CloudShell
  dependency.
- Added a proposed deployment-artifact contract for Resource Manager-created
  or edited workloads, distinguishing local-source mode from
  deployment-artifact mode, and introduced the first disabled-by-default
  Control Plane filesystem artifact store contracts, revision metadata, upload
  size/package validation, provider validation hook, provider-owned artifact
  layout metadata and layout descriptor contract, and permission constants; see
  ADR-20260711-001.
- Added the first Control Plane and remote client deployment-artifact API
  surface for resource-scoped direct host-store uploads, including store
  status, provider layout discovery, upload session creation, content upload,
  completion, revision lookup, and provider validation over completed artifact
  revisions.
- Added Resource Manager application artifact upload UI for .NET, Python,
  Java, JavaScript, and Go app resources, including provider-announced layout
  choices, resource-scoped upload/validate/apply flow, Resource Manager-owned
  artifact allocation markers, optional artifact source metadata,
  and read-only source display for launcher-authored or host graph-builder
  resources.
- Changed application artifact readiness so `artifacts.enabled` allocates a
  provider-owned resource artifact folder without requiring `artifacts.source`;
  providers now refuse start with runtime diagnostics when that folder does not
  contain a valid runnable layout.
- Added host-side ASP.NET Core `dotnetPublishedOutput` artifact support,
  including ZIP package validation, resource artifact folder materialization on
  start when source metadata is present, and `dotnet <assembly>.dll` process
  startup from the materialized folder.
- Preserved typed projected attributes when Resource Manager uploads a new
  application artifact for an existing resource, preventing scalar booleans
  such as .NET hot-reload settings from being reapplied as strings.
- Required Resource Manager application artifact creation to upload and
  validate an acceptable package before applying the resource definition.
- Documented that successfully applying a new accepted application artifact
  package advances the resource revision, while uploading bytes alone does not.
- Deleted resource-scoped application artifact revisions from the configured
  artifact store after the containing resource is successfully deleted.
- Treated ASP.NET Core artifact package changes as restart-required when the
  app is running, and covered that applying a new artifact package advances
  the resource revision.
- Materialized application artifact packages into revision-specific runnable
  directories so a newly accepted artifact does not delete files used by the
  currently running revision before restart.
- Added artifact revision provenance metadata so upload revisions are recorded
  as non-rehydratable direct uploads while future source downloads can record
  the resolved source version and rehydration capability.
- Added resource-scoped artifact revision listing and restore-origin metadata
  so re-applying a selected artifact revision creates a new resource revision
  that records which artifact revision it restored.
- Added Resource Manager artifact revision restore controls for UI-owned
  application artifact resources, with apply-only and apply-and-restart
  choices.
- Moved built-in application artifact editor registrations into the provider
  UI extension, enabled a development host filesystem artifact store by
  default, and added a real `CloudShell.Host` smoke test covering Resource
  Manager create UI, direct upload, provider validation, template apply,
  ASP.NET Core artifact materialization, startup, and revision listing.
- Preserved `artifacts.source` as a structured attribute across JSON template
  apply requests so uploaded application artifact references survive the UI
  and API path used by host lifecycle actions.
- Renamed the ASP.NET Core project resource type surface to `.NET app`,
  including the `application.dotnet-app` resource type id,
  `applications.dotnet-app` provider id.
- Renamed the project-path launcher helper to `AddDotnetProject(...)` so the
  common project-backed samples use the explicit project shortcut, while
  `AddDotnetApp(...)` remains the flexible `.NET app` builder entrypoint for
  fluent project or future executable configuration.
- Added `.NET app` executable source mode through the flat `executablePath`
  attribute and `.WithExecutablePath(...)`, starting local assemblies with
  `dotnet <path>` while preserving the existing project mode.
- Guarded `.NET app` YAML serialization so local-source `executablePath`
  remains a flat resource-type-local attribute, separate from application
  artifact upload semantics.
- Added `ResourceManager:AllowLocalPathResourceDefinitions` to gate
  host-readable local path attributes such as `project.path` and
  `executablePath` during ResourceDefinition apply; hosted defaults keep it
  disabled while local development hosts enable it for launcher-authored
  graphs.
- Added `ApplicationResources:HostRunResourceTypesEnabled` so hosted
  CloudShell profiles can keep host-run application resource types disabled by
  default while leaving container apps as the normal application creation
  mode; `CloudShell.LocalDevelopmentHost` enables them by default for
  launcher-driven local development.
- Added `DeploymentArtifacts:Enabled` so application artifact layout, upload,
  validation, revision, apply, and restore operations are explicit host opt-in
  features in addition to store configuration.
- Fixed Resource Manager template export for launcher-authored resources that
  are not assigned to a resource group by adding an ungrouped export scope.
- Stabilized resource model provider and sample smoke coverage after the
  `.NET App` rename and local-path ResourceDefinition gate.
- Clarified resource attribute naming guidance so resource-type-local
  attributes prefer flat lower-camel names and use dotted names only for
  intentional shared namespaces or ResourceDefinition document groups.

### 2026-07-10

#### Changed

- Moved the Application Topology SQL credential exchange from a sample-local
  endpoint into the SQL Server provider-owned `/api/sql-server/v1/credentials`
  endpoint, projected that endpoint into ASP.NET Core project environments
  when they reference SQL Server resources, and documented the remaining
  supported sample MVP seams.
- Removed Application Topology's hand-authored `CLOUDSHELL_IDENTITY_*`
  workload variables so the API receives its built-in identity credential
  environment through the normal `WithIdentity(...)` runtime resolver.
- Made Application Topology honor `CLOUDSHELL_LOCAL_HOSTS_FILE` for local DNS
  name-mapping reconciliation and added smoke coverage for the generated hosts
  entry.
- Clarified the deferred container app runtime bridge so mapped apps report
  unknown runtime state and lifecycle actions return a warning instead of
  appearing to start without materialization.
- Added a Maven descriptor and dependency-free self-test for the experimental
  Java runtime SDK so its Configuration Store, Secrets Vault, endpoint
  discovery, and credential-chain behavior can be verified like the other
  language SDKs.
- Restored the Java container app sample's missing `App/build.sh` helper so
  `./cloudshell.sh build-app`, `run`, `apply`, and app lifecycle helpers can
  compile the workload jar before invoking the launcher.
- Suppressed npm wrapper logs and made npm execution directory-independent in
  the TypeScript container app sample helper so `./cloudshell.sh template`
  emits machine-readable JSON like the other language container samples.
- Added a `template` command to the TypeScript AppHost sample helper and made
  its npm-backed commands run from the sample directory so they work when
  invoked from the repository root.
- Added a `sdk/python/cloudshell/test.sh` entrypoint for the Python runtime SDK
  so its Configuration Store, Secrets Vault, endpoint discovery, and
  credential-chain tests can run without a `pytest` dependency.
- Pinned the TypeScript launcher and runtime SDK sample manifests to the
  documented TypeScript 5.9.3 compiler version so fresh installs do not drift
  from the checked-in lockfiles.
- Corrected the Python runtime SDK package metadata to require Python 3.10 or
  later, matching its type-hint syntax and avoiding an unsupported Python 3.9
  install claim.
- Added TypeScript launcher coverage for the shared JavaScript app parity
  fixture so the TypeScript builder is compared against the same
  ResourceTemplate shape as the C# and Python launchers.
- Added Go launcher coverage for a shared Go app parity fixture so the Go
  builder compares its full ResourceTemplate shape against fixture testdata in
  addition to focused assertions.

### 2026-07-06

#### Changed

- Added `samples/RoboticMowerIoT`, a C# launcher-authored CloudShell IoT
  sample with a React operator frontend, a SignalR container backend, a Device
  Registry resource, and a standalone simulated mower device that enrolls
  through the registry API before reporting telemetry. The backend models mower
  identity separately from transient SignalR connections so duplicate simulator
  clients can attach to the same mower id. `CloudShell.LocalDevelopmentHost`
  now registers the local Docker container-app runtime so launcher-authored
  container app samples can start through the shared host.
- Updated `samples/RoboticMowerIoT` so mower devices no longer use SignalR.
  The simulator now reports position and state through Device Registry MQTT
  twin sync, the backend writes start/stop commands as registry desired state,
  and the React frontend receives registry-observed state through the backend
  SignalR hub.
- Added desired-state mowing pattern control to `samples/RoboticMowerIoT`, with
  lane, spiral, and wander patterns reported by the simulator and managed from
  the React frontend through the backend and Device Registry.

### 2026-07-05

#### Changed

- Added an experimental Python launcher package under
  `Launchers/Python/cloudshell`, converted `samples/PythonAppHost` to a
  Python-authored AppHost script, and documented the template/apply/start/run
  launcher path for Python resource declarations.
- Added Python script launcher support to the sample smoke harness and restored
  `samples/PythonAppHost` to supported-host readiness coverage.
- Added a shared JavaScript-app launcher parity fixture, covered it from the
  C# and Python launcher tests, and corrected the Python Secrets Vault provider
  id to `secrets-vault`.
- Updated the root and samples README files to include the Python launcher,
  `application.python-app`, and `samples/PythonAppHost`.
- Added a Python app resource model slice with `application.python-app`,
  `AddPythonApp(...)`, process lifecycle/log/monitoring support, Resource
  Manager projection, sample coverage, and resource documentation.
- Moved Resource Manager Device Registry device inspection into a dedicated
  device details view.
- Added sample device app logs for enrollment, heartbeat, twin sync, and
  Configuration Store reads.
- Added an experimental Device Registry MQTT publish path for device heartbeat
  and reported-state sync messages, including an optional embedded MQTT
  endpoint, device identity credential validation, C# client helpers, sample
  wiring, and smoke coverage.
- Hardened Device Registry MQTT publish handling so invalid sessions, unknown
  registry topics, missing registries/devices, revoked devices, and malformed
  JSON payloads are rejected without mutating device state.
- Added MQTT response-topic sync support so Device Registry devices can receive
  the same desired-state response payload over MQTT that HTTP sync returns.
- Recorded Device Registry last-seen transport for HTTP and MQTT contacts and
  showed device presence with a colored indicator dot in the device list and
  details views.
- Added reversible Device Registry disable/enable lifecycle operations that
  block token issuance and MQTT authentication while keeping revoke as the
  terminal access removal path.
- Added an Event Broker resource model slice with `event.broker`,
  `AddEventBroker(...)`, protocol endpoint projection for MQTT, HTTP, AMQP,
  Kafka, Event Hubs, and NATS style transports, generic Resource Manager
  registration, a local HTTP retained event log, a separate `EventBrokerClient`,
  a Resource Manager Streams tab, and Device Registry sample publisher/consumer
  coverage for the event-transport boundary; see ADR-20260705-001.
- Projected configured Device Registry MQTT endpoints into Resource Manager
  endpoint details alongside the HTTP registry endpoint.
- Hardened Device Registry enrollment so matching subject prefixes and
  self-asserted claims are no longer enough to mint device credentials.
  Enrollment now requires a provider-owned service token configured outside
  the resource graph, and the Device Registry sample passes that token through
  local host/device-app configuration.
- Hardened the Event Broker retained event log so stream listing, event reads,
  and event publishing require CloudShell bearer tokens with broker-specific
  resource permission claims. `EventBrokerClient` now supports
  `CloudShellResourceCredential`, and the Device Registry sample grants enrolled
  devices broker publish access for check-in events.
- Updated the Resource Manager Event Broker Streams tab to call the protected
  retained event API with a short-lived broker read token instead of anonymous
  HTTP.
- Added a profile-backed `CloudShellProfileCredential` source to the default
  resource credential chain. Local tools and remote Control Plane clients can
  now resolve the active developer profile from `~/.cloudshell/config.json` or
  `CLOUDSHELL_CONFIG_DIR`, with `CLOUDSHELL_PROFILE` profile selection and a
  first `staticBearer` credential kind for inline test tokens or local token
  files; see ADR-20260705-002.
- Added matching TypeScript and Java workload identity and profile credential
  resolvers so their default SDK credential chains check injected
  `CLOUDSHELL_IDENTITY_*` client credentials first, then environment bearer
  tokens, then the shared CloudShell profile. The TypeScript Configuration Store
  sample now relies on that default chain instead of hand-picking token
  environment variables.
- Added an experimental Go runtime SDK under `sdk/go/cloudshell` with the same
  default credential order and a Configuration Store client. The Go app sample
  now exposes a `/configuration` route that uses the SDK against the injected
  Configuration Store endpoint.
- Extended the experimental TypeScript, Go, and Python runtime SDKs so each
  provides basic Configuration Store and Secrets Vault clients backed by the
  shared CloudShell identity, environment-token, and profile credential chain.
- Projected CloudShell resource identity environment variables through the
  normal runtime environment path for JavaScript, Java, Go, Python, ASP.NET
  Core, and container app workloads so containerized apps can use the same
  credential contract as local app resources.
- Added resource identity and access-grant declaration helpers to the
  TypeScript, Java, Go, and Python launchers so Configuration Store and Secrets
  Vault read grants can be authored consistently outside the C# launcher path.
- Added Python launcher container app projection so Python-authored app graphs
  can emit `application.container-app` resources with container image, build
  metadata, replicas, and endpoint requests.
- Updated `samples/PythonAppHost` so the launched Python workload declares a
  resource identity, receives Configuration Store and Secrets Vault endpoint
  variables, and reads both services through the Python runtime SDK.
- Added `samples/GoContainerApp`, a Go launcher sample that declares a Go app
  as an `application.container-app`, seeds a Configuration Store, and proves
  the launched container workload can read settings through the Go SDK default
  credential chain.
- Extended `samples/GoContainerApp` with a Secrets Vault, resource identity
  provisioning, read grants, and SDK-backed secret resolution from the launched
  container without returning secret values.
- Added JavaScript app service-discovery environment projection so JavaScript
  process and container-projected workloads receive referenced Configuration
  Store and Secrets Vault SDK endpoint variables like the other app providers.
- Updated `samples/JavaScriptContainerApp` so the Node.js container app reads
  Configuration Store and Secrets Vault through the TypeScript runtime SDK
  using injected service-discovery and workload identity variables.
- Added `samples/TypeScriptContainerApp`, a TypeScript launcher-authored
  JavaScript container app sample that uses the TypeScript runtime SDK,
  service discovery, resource identity provisioning, and Configuration
  Store/Secrets Vault read grants from inside the launched container.
- Added `samples/PythonContainerApp` and `samples/JavaContainerApp` as
  language-specific container app proofs for Configuration Store, Secrets
  Vault, resource identity grants, and runtime SDK credential resolution. The
  Java container sample builds the app with Maven before packaging the image.
- Documented container app sample parity, runtime/tooling versions, and the
  new-language support checklist for SDK and launcher integrations.
- Updated the CloudShell CLI Control Plane API calls and daemon readiness checks
  to fall back to the active CloudShell profile when no explicit bearer token or
  `CLOUDSHELL_CONTROL_PLANE_TOKEN` is supplied.
- Added an explicit `Microsoft.OpenApi` 3.7.0 dependency for OpenAPI-enabled
  hosts so the vulnerable transitive 3.3.1 package is no longer resolved.
- Recorded the enrollment profile name and kind on enrolled Device Registry
  devices and surfaced that attribution through API/client responses and the
  Resource Manager device list.
- Added Resource Manager Device Registry twin details and desired-state editing
  for enrolled devices.
- Added an MVP Device Registry twin sync path with desired/reported state
  versions so low-power devices can wake, report state, and pull updated
  desired state through the device identity.
- Added an opt-in Device Registry heartbeat stale-after policy and computed
  device presence values for registry responses and Resource Manager device
  listings.
- Added a read-only Resource Manager Enrollment profiles tab for Device
  Registry resources and moved Device Registry tabs into the General section.
- Completed the Configuration Store terminology migration from entries to
  settings across the service API, resource attributes, permissions, runtime
  manager, app/environment references, launchers, samples, Resource Manager UI,
  and SDK documentation. Configuration Store settings are plain name/value data
  without an `isSecret` marker; sensitive values belong in Secrets Vault.
- Moved the Configuration Store Settings tab and Secrets Vault content tabs
  into the Resource Manager General section instead of giving each small
  collection view its own same-named section.
- Added `samples/ReactTypeScriptApp`, a TypeScript launcher sample that
  declares a React/Vite frontend, a Node backend API, a Configuration Store
  dependency, and a load-balancer resource, with sample smoke coverage for the
  package-backed TypeScript AppHost path.

### 2026-07-04

#### Changed

- Added host-local endpoint allocation policy for conventional and automatic
  ports. `ProviderDefault` endpoints now use the resource's conventional port
  and fail when it is unavailable, while `Auto` endpoints can fall back to the
  configured automatic port range. Endpoint allocation now scopes conflicts by
  network, address, and port for virtual bindings while preserving host-local
  loopback conflicts, and built-in endpoint descriptors mark app-style
  resources as remappable while SQL Server and RabbitMQ stay conventional-port
  first.
- Added the first Device Registry MVP: `iot.device-registry` resource type,
  C# `AddDeviceRegistry(...)` builder, certificate trust references,
  enrollment policy attributes, lifecycle-backed standalone
  `CloudShell.DeviceRegistryService`, a separate enrolled-device store,
  built-in authority device credential registration, and public
  `DeviceIdentity` principal-kind support. Added a generic Device Registry
  client and sample app that enrolls the current machine, reports basic
  platform/runtime properties, and reads Configuration Store settings with the
  issued device identity. Added a Resource Manager Devices tab for enrolled
  device identity metadata, claims, and reported properties. Enrollment
  profiles now distinguish individual and group enrollment intent and carry
  the target resource permissions provisioned for matching devices; see
  ADR-20260704-002.
- Added Device Registry presence and revocation support. Enrolled device
  records now track status, last-seen timestamp/source, and revocation
  metadata; device clients can send authenticated heartbeat check-ins; registry
  operators with device-management permission can revoke a device identity; and
  revocation unregisters the built-in device identity client so future token
  requests are rejected. The Device Registry sample now exercises enrollment,
  heartbeat, configuration access, revocation, and post-revocation token
  denial.
- Added Device Registry device-management cleanup. The registry service,
  client, launcher runtime manager, and Resource Manager Devices tab now
  support removing enrolled-device records, while the Devices tab also exposes
  revoke access for the selected device through the running registry service.
- Added typed Secrets Vault certificate support for future TLS/HTTPS flows:
  `CertificateReference` and resolver contracts, create-only
  `seed.certificates` resource-template input, provider-owned runtime
  certificate storage, protected vault certificate service/client reads,
  cross-language launcher authoring helpers, safe certificate counts/metadata,
  and export stripping so certificate payloads do not become accepted graph
  state; see ADR-20260704-001.
- Added Resource Manager certificate management for graph-backed Secrets Vault
  resources, including upload/paste support, one-click self-signed development
  certificate generation, masked preservation of existing values, and load
  balancer HTTPS entrypoint certificate references that validate the target
  vault without projecting certificate material through the load balancer.
- Replaced Configuration Store and Secrets Vault seed authoring helpers with
  declarative seed builders across C#, TypeScript, Go, and Java launchers:
  `WithSeed(seed => seed.Setting(...))` for Configuration Store settings and
  `WithSeed(seed => seed.Secret(...).Certificate(...))` for Secrets Vault
  values. Configuration Store references now use `Setting(...)` in builder
  APIs while the ResourceDefinition wire attribute remains `seed.entries`.
- Added Traefik load-balancer HTTPS certificate materialization: Resource
  Manager resolves HTTPS entrypoint `certificateRef` values through the
  protected Secrets Vault runtime, Traefik writes provider-owned PEM
  certificate/key files and references them from dynamic configuration, delete
  cleanup removes generated certificate files, TypeScript/Go/Java launchers can
  declare certificate-backed load-balancer entrypoints, and
  `samples/CertificateLoadBalancer` verifies the end-to-end graph path.
- Added Resource Manager load-balancer certificate selection and entrypoint
  projection: load-balancer resources now expose `loadBalancerEntrypoints`
  through the Control Plane API/client so HTTPS `certificateRef` metadata is
  preserved in the edit view, the add/update forms can choose same-group
  Secrets Vault certificates, and Traefik PFX/P12 materialization failures are
  reported as resource diagnostics instead of leaking provider exceptions.
- Enabled versioned Secrets Vault graph resolution for secret and certificate
  references. Specific versions now resolve against runtime vault entries, and
  references without a version use the last matching entry for the requested
  name, matching the protected Secrets Vault service read behavior.
- Added automatic Secrets Vault runtime version creation for secret and
  certificate writes. Unversioned writes receive generated version IDs, and
  changing the payload of an existing version preserves the previous payload
  while storing the replacement under a new generated version.
- Added a RabbitMQ credential endpoint that lets workloads present their
  CloudShell resource identity token, request access to a target RabbitMQ
  resource, and receive grant-derived RabbitMQ-native credentials after the
  provider checks declared broker grants, reconciles access, and records the
  credential request as a resource event.
- Updated the RabbitMQ messaging sample to use CloudShell-managed RabbitMQ
  bootstrap credentials and have both .NET and Java clients request
  RabbitMQ-native credentials through CloudShell before connecting.
- Persisted local-development RabbitMQ managed bootstrap credentials in
  provider-owned runtime state so CloudShell can continue using the generated
  broker administrator account after a host process restart while the container
  remains running.
- Enabled the local development host to provide the built-in resource identity
  authority by default, preserve template-authored identity metadata on
  resource registrations, and provision `identity.provisionOnStartup`
  identities when templates are applied after host startup.
- Added a RabbitMQ Resource Manager Dashboard tab backed by the RabbitMQ
  Management HTTP API, including broker overview counters, RabbitMQ-style
  publish/deliver/ack throughput charts from message-rate samples, queue-depth
  visualization, per-queue counters, auto-refresh, and dark-mode-aware chart
  styling without routing the view through the shared telemetry surfaces.
- Added `CloudShell.RabbitMQ.Client`, a lightweight .NET workload client that
  resolves RabbitMQ-native username, password, and virtual-host access from a
  CloudShell resource identity credential and produces configured
  `RabbitMQ.Client` connection factories without exposing broker bootstrap
  credentials to applications.
- Updated the C# RabbitMQ messaging sample workload to use
  `CloudShell.RabbitMQ.Client` instead of hand-coding the RabbitMQ credential
  endpoint exchange; the Java workload continues to exercise the direct
  token-and-endpoint protocol.
- Added RabbitMQ messaging sample trace integration for both the C# and Java
  workloads, including HTTP publish spans, RabbitMQ publish/consume spans, and
  RabbitMQ `traceparent` propagation so CloudShell can show correlated traces
  across both apps.
- Added Maven and Gradle build-on-start support to `application.java-app`
  resources as provider-owned Java app behavior, including
  `AddJavaMavenApp(...)` and `AddJavaGradleApp(...)` C# builder shorthands,
  Java launcher template emission, build output capture, Java build execution
  before Docker image creation for `AsContainerApp(...)` projections, and
  failed-build diagnostics that prevent the JVM process from starting.
- Added `AsContainerApp(...)` as the preferred C# project-to-container builder
  method for JavaScript, Java, and Go app resources, removed the older
  `AsContainer(...)` methods, and updated in-repo samples, tests, and
  documentation to use the more descriptive name.

### 2026-07-03

#### Changed

- Added portable resource-template attributes for CloudShell resource identity
  and access grants. `identity.*` and `access.grants` are now interpreted by
  the Control Plane template apply path and emitted by the C# resource builder
  helpers, giving non-C# launchers the same declaration shape without mixing
  Resource Manager identity metadata with provider-native service
  credentials.
- Added RabbitMQ provider-owned `user.*` and `vhost` resource configuration,
  including local Docker runtime projection, management API virtual-host
  selection, secret projection filtering for generated Resource Manager
  attributes, and a RabbitMQMessaging sample update that uses the standard
  `.WithIdentity(...)` and `.Allow(...)` builder APIs.
- Added Resource Manager diagnostics for resources that declare required
  persistent volume target paths but do not have a declared volume mount,
  including the SQL Server data path warning for `/var/opt/mssql`.
- Added `application.rabbitmq` as a managed RabbitMQ broker service resource
  with ResourceDefinition builders, AMQP and management endpoint projection,
  optional volume mounting at `/var/lib/rabbitmq`, standard lifecycle actions,
  generated Resource Manager UI registration, and an opt-in local Docker
  runtime adapter using `rabbitmq:3-management`. `CloudShell.LocalDevelopmentHost`
  registers the runtime for launcher-authored resources, and
  `samples/RabbitMQMessaging` demonstrates .NET and Java app resources
  exchanging fan-out events through the broker. Specialized broker-native
  Resource Manager UI is deferred while the RabbitMQ management endpoint
  remains the supported path for queues, exchanges, bindings, users, virtual
  hosts, and policies; see ADR-20260703-003.
- Added initial RabbitMQ access-control plumbing with publish, consume,
  configure, and reconcile permission constants, a
  `application.rabbitmq.reconcile-access` resource operation,
  `IRabbitMQAccessReconciler`, and pending grant-status reporting for
  RabbitMQ grants until a provider can materialize broker-native users and
  permissions.
- Added a RabbitMQ Management API-backed access reconciler for local and
  compatible RabbitMQ runtimes, mapping CloudShell resource-identity publish,
  consume, and configure grants to broker-native users and virtual-host
  permissions without projecting credential material through resources.
- Added RabbitMQ Management API-backed grant-status inspection so reconciled
  publish, consume, and configure grants can report applied, drifted, not
  applied, failed, or unknown based on observed broker-native virtual-host
  permissions.
- Added RabbitMQ-specific grant options to the generated Resource Manager
  Access control tab so CloudShell publish, consume, and configure grants map
  to RabbitMQ broker permissions through the provider status/reconcile path
  without introducing a separate broker access management surface.
- Added a focused RabbitMQ Broker Resource Manager tab that summarizes broker
  state, projected AMQP and management endpoints, access reconciliation
  availability, and links to the RabbitMQ management UI without duplicating the
  broker-native administration surface.
- Added a Resource Manager Messaging tab group and placed RabbitMQ Broker and
  Topology views directly after General, ahead of Networking and Storage.
- Added RabbitMQ container log source support so local Docker-backed broker
  stdout and stderr are available through the generated Resource Manager Logs
  tab.
- Made `CloudShell.LocalDevelopmentHost` register the built-in resource
  identity provider as the default local provider and project launcher
  appsettings-defined `ResourceIdentity:BuiltIn:Users` as local Access control
  principals.
- Added a RabbitMQ Management API-backed topology reader and read-only
  Resource Manager Topology tab for broker-native queues and exchanges,
  keeping provider-owned credentials behind the RabbitMQ provider boundary.
- Extended the RabbitMQ Management API-backed topology reader and Resource
  Manager Topology tab with broker-native bindings so users can inspect
  exchange-to-queue relationships without creating CloudShell child resources
  or exposing provider-owned credentials.
- Hardened sample smoke cleanup so runtime-scoped RabbitMQ sample containers
  left by interrupted Docker-backed smoke runs are removed by the shared sample
  cleanup fixture.
- Fixed the ProjectReference launcher sample so trace and metric ingest
  endpoints derived for child app resources prefer the active
  `CLOUDSHELL_CONTROL_PLANE_URL`, keeping smoke tests and non-default launcher
  ports from posting observability data to the sample default endpoint.
- Added an intent-first resource authoring proposal that scopes a future
  smarter Resource Manager authoring UI for starting apps with AI assistance,
  drafting starter structures and `ResourceTemplate` graphs from high-level
  user intent while preserving provider validation, explicit review, safe
  secret handling, and the normal apply boundary.
- Added an integration story feature doc that defines minimum expectations for
  launchers, Control Plane clients, Configuration Store and Secrets Vault
  runtime clients, and resource builder API parity across language
  integrations.
- Added initial Go launcher support under `Launchers/Go/cloudshell` with
  hand-authored ResourceTemplate builders for Go apps, Configuration Store,
  Secrets Vault, and host networks; template/apply/start/run helpers; package
  tests; and a `samples/GoAppHost` launcher sample that targets the local
  development host. This is Go launcher support only; provider authoring
  remains C#-only.
- Clarified sample authoring guidance so ordinary application/resource
  authoring samples use launchers against `CloudShell.LocalDevelopmentHost`,
  while full C# host samples are reserved for host composition, split hosting,
  host-local extensions, or temporary sample-local runtime seams.
- Migrated suitable C# sample entry points (`ProjectReference`,
  `JavaScriptApp`, `JavaApp`, and `GoApp`) from full sample hosts to C#
  launcher AppHosts that define resource graphs and start/apply against
  `CloudShell.LocalDevelopmentHost` by runtime configuration, with AppHost
  `appsettings.json` forwarded as delegated host configuration.
- Added `application.go-app` as a first-class Go app resource with C#
  ResourceGraph builders, local `go run` or binary-backed process lifecycle
  operations, logs, monitoring, endpoint projection, service-reference binding
  variables, Resource Manager UI registration, docs that clarify C#-only
  provider authoring, and a C#-hosted Go app sample. Go launcher support is
  deferred to a later slice.
- Added a top-level `Launchers/` folder for language app-host launcher
  packages, moved the C# launcher and TypeScript launcher package under it,
  and introduced `Launchers/Java/cloudshell-launcher` as an experimental Java
  ResourceTemplate builder package consumed by `samples/JavaAppHost`; see
  ADR-20260703-001.
- Added Java launcher lifecycle helpers for template apply, daemon-backed
  start, and foreground run so Java App Host code can start the host, apply
  the template, and keep the host tied to the launcher command lifetime.
- Added Java launcher `dependsOn(...)` resource builder support and updated
  launcher samples so app start helpers use dependency startup for referenced
  Configuration Store and Secrets Vault resources.
- Aligned C#, TypeScript, and Java launcher lifecycle verbs so `apply` targets
  an already-running Control Plane, `start` uses daemon startup/reuse, and
  `run` owns a foreground host process for the launcher command lifetime.
- Updated foreground launcher runs to print the usable local CloudShell UI URL
  after the host is ready and the template has been applied.
- Restored Resource Manager management tabs for graph-backed Configuration
  Store entries and Secrets Vault secrets. The tabs update provider-owned
  runtime data and sidecar service definition files without projecting values
  through Resource graph attributes; existing secret values remain masked and
  are preserved unless replaced.
- Added create-only resource-definition seed attributes for Configuration
  Store settings (`seed.entries`) and Secrets Vault secrets (`seed.secrets`),
  removed the fixed `configuration` resource-definition
  property in favor of ordinary attributes, wired C#, TypeScript, and Java
  resource builders/launchers to emit grouped template attributes, and updated
  launcher samples to seed development settings and secrets. Seed values
  materialize into provider-owned runtime state after create commits, are
  rejected on update, and are omitted from accepted graph state and default
  template export.
- Updated the cross-language local-development proposal and roadmap to
  prioritize NuGet/.NET-tool CLI distribution with a default
  local-development host daemon path before broader launcher and SDK hardening.
- Clarified container app cookie session affinity documentation so it states
  that sticky cookies affect ordinary HTTP requests as well as SignalR and
  WebSocket setup flows, documented current provider enforcement limits, and
  recommends leaving affinity disabled for stateless replicated services.
- Shortened the SignalR container app sample's cookie session affinity window
  to five minutes and made its frontend proxy avoid storing backend affinity
  cookies, so stickiness covers connection setup and reconnects without
  turning later site visits into durable replica placement.

### 2026-07-02

#### Changed

- Added `application.java-app` as a first-class Java/JVM app resource with
  ResourceGraph builders, local process lifecycle operations, logs,
  monitoring, endpoint projection, service-reference binding variables,
  Resource Manager UI registration, TypeScript launcher support, Java SDK
  Configuration Store and Secrets Vault clients, and Java app/launcher
  samples. Java launcher package extraction is tracked by ADR-20260703-001.
- Added `CloudShell.AppHost.Launcher`, a lightweight C# launcher/app-host
  authoring package that reuses Resource Model builders without referencing
  Control Plane or UI hosting, plus `CloudShell.LocalDevelopmentHost` as the
  stable built-in Control Plane/UI/provider host profile used by launcher
  samples.
- Added a launcher-friendly CloudShell data directory setting, CLI
  `--data-dir` forwarding, and C#/TypeScript sample defaults so launched local
  development hosts can keep databases and CloudShell-owned data files next to
  the launcher project.
- Added a reusable Resource Model containerization decorator path, enabled
  JavaScript app resources to project as Dockerfile-backed container apps with
  replica scaling, and split that flow into a dedicated JavaScript container
  app sample.
- Updated the JavaScript app and TypeScript app-host samples to keep
  Configuration Store resource endpoints as service base URLs while passing
  canonical `/api/configuration/stores/{resource-id}/entries` URLs to the
  JavaScript app through environment variables.
- Added JavaScript app start, stop, and restart operations backed by a local
  package-manager process runtime, including Resource Manager state, logs, and
  process monitoring projection for the running Node.js process.
- Added sample-local `cloudshell.sh` helpers for the JavaScript app and
  TypeScript app-host samples so developers can run the app host in the
  foreground and use CLI resource/UI commands against that running host, while
  keeping daemon commands available for daemon-specific testing.
- Scoped implicit local Docker container-app materialization names to the
  running CloudShell host instance so concurrent samples or smoke tests with
  the same resource IDs cannot reuse the wrong Docker containers or ingress,
  while keeping scoped replica network aliases within Docker DNS label limits.
- Updated the SignalR container app sample to use the default negotiated
  SignalR flow through a same-origin frontend proxy backed by container app
  cookie session affinity, matching the standard ingress behavior expected for
  replicated stateful HTTP workloads without forcing WebSockets.
- Fixed local Docker container app runtime resource projection to avoid
  blocking synchronously on the resource graph async snapshot path, preventing
  Resources-view polling from contributing to shutdown hangs.
- Fixed the JavaScript app sample host to configure the Configuration Store
  runtime service project from the repository root, so starting the sample
  Configuration Store resource no longer resolves a missing project under the
  sample host directory.
- Updated local Docker container app ingress reconciliation to build Traefik
  backends from the orchestrator-selected replica group when deployment
  routing supplies one, keeping direct runtime behavior as the fallback.
- Updated local Docker container app routing reconciliation to choose the
  ingress endpoint from service-routing binding definitions when present,
  while keeping the first HTTP endpoint as the direct-runtime fallback.
- Updated the local Docker container-app runtime to handle declared
  `application.container-app` resources without per-app runtime registration,
  deriving default Docker names from the resource id and using resource
  `project.path` or build metadata when publishing is needed. SignalR and
  JavaScript container app samples now register the Docker runtime once and
  keep build source on the resource declaration.
- Added Resource Model graph validation for load-balancer routes that reference
  undeclared entrypoints, surfacing the error before provider execution.
- Extended Resource Model graph validation for load-balancer duplicate
  entrypoints, duplicate route IDs, incompatible route protocols, and
  conflicting route matches.
- Added Resource Model graph validation for load-balancer route target
  references, including missing targets, invalid addressing or relationship
  metadata, declared type mismatches, and invalid backend resource types.
- Added Resource Model graph validation for load-balancer route target endpoint
  names when the target resource declares endpoint requests.
- Updated container app Deployment, Revisions, Scale and replicas, and
  Monitoring views to use Control Plane deployment records and live replica
  resources instead of the empty pre-Resource Model history fallback, including
  local-process replica memory metrics.
- Added per-container-app replica slot reconciliation status to the Scale and
  replicas view so materialized slots show repair, unhealthy, and last-result
  state without requiring the global environment page.
- Updated container app Scale and Monitoring empty-runtime states to report
  stopped or not-yet-materialized replicas as zero or not observed instead of
  old projection placeholders.
- Updated container app Monitoring network fields to show when per-replica
  network counters are not collected by the active runtime instead of
  presenting them as missing values.
- Updated container app Monitoring metric summaries and replica rows to show
  missing CPU, memory, network, and process counters as not collected instead
  of mixing missing values with zero totals.
- Updated container app Monitoring configured replica counts to use the same
  deployment-requested replica attributes as Deployment and Scale views.
- Updated container app Monitoring revision summaries to infer the active
  runtime revision from materialized replica resources when deployment
  projection attributes are unavailable.
- Added a separate Usage workspace with in-memory usage sample recording,
  aggregate statistics queries, remote Control Plane API/client methods, and
  environment-wide usage graphs with short-horizon trend projections.
- Added automatic usage recording from resource monitoring snapshots so
  provider-exposed CPU, memory, network, process, and other monitoring metrics
  are retained as per-resource usage samples.
- Surfaced Usage in sample shell menus and resource Management tabs, and
  replaced the dashboard's log-style layout with usage-specific filters,
  trend panels, and tables.
- Added auto-refresh to the Usage dashboard and resource Usage tabs so newly
  recorded usage samples and statistics update without leaving the view.
- Added opt-in database-backed usage sample persistence with per-resource
  retention so usage statistics can survive CloudShell host restarts.
- Updated the Usage dashboard to prioritize CPU, memory, network, process,
  and storage usage summaries and visually group priority trends by resource
  before the full metric and sample detail tables.
- Added observed volume max-size limits and local filesystem volume monitoring
  so used bytes, configured max size, remaining bytes, utilization, and
  max-size-reached warnings are retained as per-resource usage samples, with a
  fixed-size quota visualization for current monitoring snapshots.
- Fixed Resource Manager freezes caused by the Resource Model bridge blocking
  synchronously on async graph snapshots while listing resources.
- Added volume usage previews to application storage mount rows so resource
  consumers can see mounted volume usage in context.
- Updated the SignalR container app sample to start Docker-backed API replicas
  through the default container host resource instead of the local process
  runtime.
- Renamed the shell observability workspace to Telemetry with canonical
  `/telemetry` routes while keeping the old `/observability` routes as
  compatibility aliases.
- Updated container app Deployment details to prefer the active deployment
  record for the running image, service, and replica group while preserving the
  latest deployment attempt status.
- Updated container app Deployment runtime details to infer service and replica
  group names from live materialized replica resources when deployment records
  and projection attributes are unavailable.
- Updated local Docker container app runtime replica resources to project
  deployment service, replica group, and runtime revision attributes directly.
- Updated local-process container app runtime replica resources to project the
  same deployment service, replica group, and runtime revision attributes.
- Updated local Docker and local-process container app replica telemetry to tag
  runtime observability scopes and OTEL resource attributes with the active
  deployment revision.
- Centralized container app image revision ID generation so deployment records
  and local runtime replica projections use the same hash convention.
- Updated container app Revisions to infer the active revision from live
  materialized replica resources when deployment history is not available.
- Updated container app Revisions to fall back to the requested resource image
  and live replica runtime revision when deployment record details are
  incomplete.
- Updated container app Deployment status to fall back to Resource Manager
  resource state when deployment records and deployment projection attributes
  are not available.
- Fixed container app Deployment materialized/projected replica count parsing
  so a projected value of zero remains zero instead of being clamped like a
  requested replica count.
- Updated application Storage views to show declared volume attachments as
  storage rows when runtime workload mount details are not projected yet,
  while still surfacing application-level mount materialization status.
- Updated single-instance container app Deployment summaries to show zero
  materialized runtime instances when the resource is not running or starting.
- Updated the container app Deploy image form to initialize from the requested
  resource image while the Current image summary continues to prefer the active
  running deployment image.
- Added empty deployment and replica-slot state manager fallbacks to the
  built-in Resource Manager UI extension so container app tabs degrade cleanly
  in custom hosts that do not register deployment services.
- Reworded container app Deployment, Scale, Environment, and Storage empty
  states to describe unobserved or undeclared runtime facts instead of old
  projection placeholders.
- Renamed the shared application Configuration version label from Revision to
  Resource version so it is not confused with container app deployment or
  runtime revisions.
- Updated resource log source labels to prefer producer resources and marked
  Docker container app replica logs with the replica producer resource, so
  merged container app logs identify the emitting replica.
- Updated Resource Manager timestamp rendering to treat unobserved Resource
  Model sentinel timestamps as not observed instead of displaying 1970-era
  update times.
- Updated the Metrics tab to surface current resource monitoring snapshots
  when no retained telemetry points exist, including replica monitoring
  snapshots for replicated container apps.
- Linked materialized container app replicas from the Monitoring and Scale
  tabs to their runtime replica resource details.

### 2026-07-01

#### Changed

- Added the initial `CoreShell` UI extension model with framework-neutral
  extension manifests, modules, pages, menus, sections, content references,
  authorization, module providers, and menu/page/section service contracts.
  `CoreShell.Composition` now owns the lower-level composition graph, and
  CoreShell projects into it without depending on Blazor, Fluent UI,
  CloudShell Hosting, or CloudShell-specific extension points.
- CloudShell shell extensions now register CoreShell modules for shell pages,
  menus, and settings sections. Hosting projects those modules into the
  Composition UI graph internally, keeping shell-facing extension APIs on the
  CoreShell abstraction instead of exposing Composition builders.
- CoreShell now exposes route, navigation, page materialization, and layout
  resolver contracts so shells can resolve pages, sections, navigation
  targets, and Blazor-backed content from static modules or focused dynamic
  providers without exposing Composition UI primitives.
- Added `CoreShell.Blazor` as the Blazor adapter above CoreShell. It provides
  content/layout reference helpers, default Blazor component resolvers, DI
  registration, and a page projection service that materializes CoreShell
  pages, section outlets, and sections into Blazor component descriptors
  without depending on Fluent UI or CloudShell Hosting presenters.
- CoreShell now owns section address-value resolution for full section IDs and
  child route values, and `CoreShell.Blazor` can project a section outlet by
  CoreShell page/outlet IDs. CloudShell Settings now renders through a
  CoreShell-backed tabbed layout instead of reading Composition UI section
  projections directly.
- Removed unused CloudShell Hosting Composition UI presenter components for
  composition anchors and composition-backed tabbed sections now that shell
  navigation, shell links, Resource Manager links, and Settings section
  rendering use CoreShell services.
- Removed the legacy ShellCatalog-to-Composition navigation projector and the
  obsolete CloudShell Hosting Composition ID compatibility classes. CloudShell
  navigation now flows through CoreShell menu and route services.
- Moved the remaining CoreShell-to-Composition Blazor host bridge out of
  CloudShell Hosting and into `CoreShell.Blazor`. CloudShell Hosting now
  registers and renders the shell through CoreShell.Blazor instead of
  referencing Composition UI packages directly.
- CloudShell's primary navigation menu now renders from CoreShell navigation
  and route services instead of reading the Composition UI registry directly.
- Shell chrome and dashboard page links can now use a CoreShell-backed anchor
  component for page and target resolution without depending on the
  Composition UI registry.
- Resource Manager page and resource-detail links now use a CoreShell-backed
  shell link helper across shell pages that only needed Composition UI for
  href generation, replacing the old Composition UI link helper.
- Documented the broader platform vision for CoreShell, ecosystem-neutral host
  bootstrapping and resource-graph authoring, and future clustered or
  multi-Control Plane hosting topologies.
- Added the cross-language local-development proposal and ADR, defining
  TypeScript/JavaScript and future non-C# app-host authoring around
  ResourceDefinition interchange, host launchers, generated clients, and the
  existing Control Plane authority.
- Added the first `cloudshell` CLI project with Spectre.Console output,
  Control Plane daemon start/stop/status commands, resource list and resource
  action execution over the Control Plane API, ResourceTemplate apply,
  transient bearer-token support, local hosts-file name mapping commands,
  parser and hosts-file tests, and CLI documentation.
- Added an experimental TypeScript hosting integration proof of concept under
  `Launchers/TypeScript/cloudshell`, with hand-authored builders for JavaScript apps,
  Configuration Store, default networking, typed references, endpoint requests,
  health checks, JSON ResourceTemplate emission, CLI apply integration, and a
  `samples/TypeScriptAppHost` sample that declares a JavaScript app from
  TypeScript.
- Added an experimental TypeScript Configuration Store client under
  `sdk/typescript/configuration-client`, with bearer-token requests,
  environment endpoint discovery, entry reads, portable key mapping, tests, and
  a `samples/TypeScriptConfigurationClient` runtime-consumption sample.
- ResourceDefinition and ResourceTemplate documents now serialize and
  deserialize through a shared ResourceModel YAML/JSON serializer. YAML is the
  preferred template authoring format, JSON remains available as the
  Control Plane API-compatible alternative, and Resource Manager's template UI
  exposes the format choice for export and import.
- ResourceDefinition and ResourceState computed convenience properties such as
  `ResourceAttributes`, `ResourceAttributeValues`, and capability payload
  accessors are now excluded from JSON/YAML output so authored templates only
  contain canonical document fields.
- ResourceDefinition builder output now places resource-owned `logs.sources`,
  `health.checks`, and `storage.volumeConsumer` payloads under `attributes`
  instead of nesting them under resource-level `capabilities`, while resolved
  capabilities continue to read the attribute-backed payloads for compatibility.
- Resource template serialization now projects dotted attribute IDs as nested
  document groups, such as `container.image` and `logs.sources`, while
  deserialization flattens them back to the canonical Resource model attribute
  IDs.
- Resource template documents now hoist attribute groups beside fixed resource
  fields by default, such as `container.image`, `logs.sources`, and
  `health.checks`, while still accepting the `attributes` wrapper and full
  dotted attribute names as input forms.
- The CloudShell CLI now supports `resource show <resource-id>` to inspect a
  single resource's identity, endpoints, actions, attributes, capabilities,
  and dependencies before executing operations.
- The CloudShell CLI now supports `ui open` to open an explicit UI URL, or
  best-effort open the recorded local host URL when the Control Plane host also
  serves the UI.
- Added `application.javascript-app` as a first-class JavaScript/Node.js
  application resource type with provider registration, builder support,
  Resource Manager projection, UI contribution metadata, documentation, and a
  sample showing a JavaScript app consuming a Configuration Store resource.
- Resource references in templates now support a compact `resourceId` document
  shape for common dependency references while preserving the full reference
  model for advanced relationship and addressing cases.
- Built-in Control Plane providers now expose explicit `Use*ResourceProvider`
  registration methods so hosts can compose individual provider capabilities
  while still keeping `UseBuiltInResourceModelProviders()` as the broad preset;
  provider registration ensures Resource Graph integration, and Resource Graph
  integration registers the common graph-backed runtime adapters by default.
- Added `AddCloudShellControlPlaneApplication(...)` as the opinionated
  Control Plane application setup path for built-in Resource Model provider
  defaults while keeping the CloudShell UI as an explicit host registration
  ([ADR-20260701-001](ADR.md#adr-20260701-001-keep-control-plane-application-defaults-separate-from-ui-shell-registration)).
- `AddCloudShellUi(...)` now accepts a UI registration callback so shell
  extensions, Resource Manager extensions, and provider-owned Resource Manager
  UI contributions can be registered on the UI surface instead of through the
  Control Plane builder.
- `AddCloudShellControlPlane(...)` and
  `AddCloudShellControlPlaneApplication(...)` now accept Control Plane setup
  callbacks so provider setup, identity context, and `DefineResources(...)`
  declarations can be composed as one Control Plane configuration block.
- Environment Map now has a separate Dependencies layer toggle, and dependency
  relationships to container apps resolve to the service node when the
  container app is rendered as an orchestration service boundary.
- The hosting guidance and `CloudShell.ResourceHost` sample now distinguish
  Control Plane registration from CloudShell UI registration: backend provider
  extensions are installed on the Control Plane builder, while Resource Manager
  UI contributions are installed through the `AddCloudShellUi(...)` callback.
- Removed the ambiguous combined-host registration/mapping shortcuts
  `AddCloudShell()`, `UseCloudShellAsync()`, and `MapCloudShell(...)`. Combined
  local hosts now compose the Control Plane and CloudShell UI explicitly.
- Resource groups are now declared inside `DefineResources(...)` through the
  Control Plane resource graph builder instead of on the host-level Control
  Plane builder. `AddResourceGroup(...)` returns a resource group definition
  that can be passed directly to `WithResourceGroup(...)`.
- Resource Manager graph, DNS, log, trace, metric, and observability views now
  tolerate duplicate projected resource IDs, such as declared and projected
  Host network resources, instead of throwing duplicate-key exceptions while
  building UI lookups.
- Environment Map now connects real Host network resources to local endpoint
  bindings and uses that Host network as the Internet carrier when network
  topology is enabled.
- The Resources list now hides implicit default resources by default and uses
  an Implicit resources toggle to show default Host network and default
  container host rows when needed.
- The legacy platform resource provider no longer creates a fallback Host
  network resource from an empty platform store; default Host network resources
  now come from the lazy Resource Model graph path when a resource needs one.
- `ResourceGraphBuilder` now rejects duplicate resource IDs when resources are
  added, preventing mixed explicit/default paths from defining the same
  logical resource twice.
- Control Plane `DefineResources(...)` and `DefineInitialTemplate(...)` now
  build the Resource Model graph before registering declarations, so lazy
  default resources such as the default container host are registered and can
  be resolved during dependency auto-start.
- The Environment map now renders a managed orchestration service using the
  owning resource's type, icon, internet reachability, and endpoint text when a
  service boundary is backed by a resource such as a container app.

### 2026-06-30

#### Changed

- Environment Map projection now nests service-routing bindings inside their
  owning orchestration service boundary and links actual load-balancer
  resources to the routing binding they materialize, keeping service grouping
  as the primary runtime view.
- Environment Map now includes a network topology overlay by default, with a
  toggle for hiding network resources, configured endpoint mappings, provider
  materialization links, and public internet reachability facts.
- Environment Map relationship labels are now a separate visual layer, hidden
  by default but shown for hovered or selected relationships to reduce graph
  clutter.
- Environment Map Internet topology anchors now appear only when a reachable
  carrier boundary exists, and links target that boundary, such as the Host
  network or a reachable network resource, instead of every resource that
  inherits reachability.
- Resource graph and Environment Map cards now use resource type display names
  from the shell catalog, while keeping concrete endpoint host/IP/name text
  visible on mapped resources and endpoint mapping topology nodes when the
  network topology layer is shown.
- Resource graph and Environment Map cards now use compact type/artifact icons
  instead of initials, keeping resource display names as the dominant card
  content.
- Container app ResourceDefinition builders now support app-level
  virtual-network endpoint intent, including private IP address, network
  reference, and endpoint assignment metadata, and deployment descriptors
  preserve that service endpoint metadata for orchestrator routing.
- Container app graph DNS coverage now verifies that name mappings publish
  the stable container app virtual-network endpoint as the app service name,
  instead of mapping DNS to individual replica resources.
- Container app declarations and the Scale and replicas UI now support
  app-level routing session affinity, and deployment projection carries that
  policy into orchestrator service-routing bindings; the Replicated Container
  Health sample declares cookie affinity as the first visible proof.
- The Replicated Container Health sample Traefik bridge now maps cookie
  session-affinity routing bindings to Traefik sticky-cookie configuration
  when reconciling replicated app ingress.
- Added a SignalR Container App sample that declares a Blazor WebAssembly
  frontend resource connected to a three-replica container app backend with
  cookie session affinity, leaving runtime materialization to the shared
  container app runtime/orchestrator path.
- Container app providers now include an opt-in local process runtime adapter
  that maps container app resource ids to local .NET projects, starts one
  process per requested replica slot, and exposes the declared endpoint without
  requiring each sample to implement its own runtime handler.
- Container app providers now include a deferred runtime adapter for migration
  samples that should accept graph image and replica state without materializing
  a runtime yet.
- Docker container providers now include an opt-in local Docker container
  runtime adapter for mapped resources, moving the ContainerAppDeployment
  registry runtime out of the sample-specific handler.
- SQL Server providers now include an opt-in local Docker runtime adapter for
  mapped SQL Server resources, moving the duplicated ApplicationTopology and
  ContainerHost SQL Docker lifecycle bridges into the provider boundary.
- Container app providers now include an opt-in delegating runtime handler
  that routes lifecycle, image, replica, and orchestrator-service calls to
  registered runtime targets; Replicated Container Health now uses this
  provider-owned dispatch boundary instead of a sample-local container app
  runtime handler.
- SignalR Container App sample now uses the provider-owned local process
  runtime mapping for its backend container app instead of shipping a
  sample-local `IContainerApplicationRuntimeHandler`.
- SignalR Container App ingress now keeps SignalR negotiate and WebSocket
  requests bound to the same replica by tracking negotiated connection tokens,
  proving sticky real-time routing through the local process runtime adapter.
- SignalR Container App sample derives default API, replica, and frontend
  ports from the supplied CloudShell host URL to avoid fixed-port collisions
  when running the sample with `--urls`.
- SignalR Container App sample now emits OpenTelemetry SignalR spans and
  replica-attributed SignalR metrics through the CloudShell telemetry ingest
  path, and local process container-app replicas receive the same
  observability environment as Docker-backed replicas.
- Container app resources now advertise logs, traces, and metrics through the
  Resource Model observability projection, and local process container-app
  replicas automatically expose provider-projected process log sources.
- Container app console log sources now carry a declared format, allowing
  ASP.NET Core JSON console output from local-process and Docker-backed
  replicas to be parsed as structured log entries instead of raw JSON text.
- Local-process container app runtime replicas now project `runtime.container`
  resources, allowing the Environment Map to render replica nodes inside the
  container app service and replica-group boundaries.
- Local-process container app runtime replicas now expose process-level
  monitoring snapshots, while Docker-backed replica monitoring remains scoped
  to runtime containers with provider-projected Docker container names.
- Built-in Resource Model provider registration now includes provider-owned
  runtime adapters by default, and migrated several samples from manually
  wiring individual built-in resource types to the capability-level provider
  registration path.
- Traces view no longer renders recent spans through the terminal-style log
  entry component; the page now stays focused on trace summaries until a trace
  is opened.
- Container app fallback runtime now reports a runtime-unavailable diagnostic
  instead of accepting lifecycle, image, and replica operations without
  materializing anything.
- Application Topology sample resource display names now omit the repeated
  sample prefix so graph cards remain readable.
- ResourceHost now declares every sample resource exposed by its provider so
  permissive local-development runs show the full sample topology, while the
  authenticated Alice scenario demonstrates scoped grants by allowing API read,
  database management, and no worker visibility.
- Resource graph now has an optional network topology overlay that adds
  topology relationship links and shows internet reachability as a badge on
  resource or network cards when reachability is explicitly projected, instead
  of inferring it from local public endpoint exposure or adding internet as a
  resource node.
- Resource graph and Environment Map projections now keep Application
  Topology relationships connected when logical intermediaries are hidden:
  DNS name mappings link back to their DNS zone, SQL databases expose their
  owning server, and application resources can show the effective SQL Server
  relationship inferred through a database dependency.
- Resource graph and Environment Map now show a possible-internet-connectivity
  badge for projected reachability facts and resources attached to declared
  reachable networks; the Environment Map also infers local host-network
  bindings and projects a Host network node for the implicit default host
  network.
- Resource endpoint details and active networking/hosting guidance now
  consistently call the implicit local-development topology the Host network,
  and clarify that implicit Host network and container-host defaults are still
  resources in the realized environment model.
- Resource graph now hides implicit default resources such as the Host network
  and default container host by default, while adding an explicit toggle to
  show them when the user wants the complete realized resource set.
- Resource Model builders now expose get-or-add default resource
  accessors for the Host network and default docker-compatible container host,
  matching the default-resource authoring model used by identity providers.
- Control Plane resource authoring can now retrieve host-registered identity
  provider context while keeping identity-provider registration on the host
  itself through configuration, built-in identity setup, or host-level
  `AddIdentityProvider(...)` calls.
- `resources.GetIdentityProvider()` now returns a Control Plane identity-provider
  context that exposes provider metadata and creates provider-scoped user
  principal references with `GetUser(...)`.
- Graph-backed generic container-host resources now project orchestration
  descriptors for runtime host resolution, and the SQL container-host samples
  author `DefaultContainerHost()` as a real default host resource.
- Built-in Resource model provider presets now contribute fallback default Host
  network and default docker-compatible container-host resources through the
  lazy graph-builder accessors, while explicit resources with those IDs remain
  authoritative.
- Replicated Container Health sample replica containers now carry
  replica-group and runtime-revision labels, and retired replica-group cleanup
  skips slots that have already been replaced by a newer revision so image
  rollouts do not delete the active replicas.
- Resource model container-app apply reconciliation now uses the shared
  Resource Manager deployment cleanup coordinator for post-apply replica-group
  teardown, keeping cleanup events and warning handling on the orchestration
  boundary instead of in the container-app graph reconciler.
- ResourceDefinition apply reconciliation now has a provider-facing
  `IResourceModelGraphMaterializedChangeApplier` contract for applying
  accepted graph changes to materialized runtime resources, with graph-backed
  container apps using it for image and replica-slot runtime reconciliation.
- HostVirtualNetwork now demonstrates manual network-level naming in the
  Resource model: ASP.NET Core resources can declare virtual-network-scoped
  private IP endpoint mappings, reuse port 80 on different service IPs, and
  publish DNS names through a sample-local CoreDNS zone-file provider.
- Network providers now include an opt-in graph endpoint-mapping reconciler
  that projects graph resources into the Resource Manager endpoint-mapping
  provisioner contract; HostVirtualNetwork uses it instead of a sample-local
  endpoint-mapping bridge.
- DNS zone providers now include an opt-in graph name-mapping reconciler that
  projects graph DNS zone/name-mapping resources into the Resource Manager
  name-publishing provider contract; LoadBalancer and HostVirtualNetwork use
  it instead of sample-local DNS reconciler registrations.
- Built-in Resource model providers now expose
  `AddBuiltInResourceModelRuntimeAdapters()` and
  `UseBuiltInResourceModelRuntimeAdapters()` as explicit local-runtime
  composition helpers for provider-owned Resource Model runtime adapters,
  reducing sample setup without hiding runtime materialization inside resource
  type registration.
- Container app providers now own the local container-app process command
  runner used by ReplicatedContainerHealth runtime materialization, removing
  another sample-local runtime infrastructure piece while leaving the
  sample-specific Docker/Traefik bridge as the next provider-runtime cleanup
  target.
- Container app providers now also register local runtime-container log and
  monitoring providers for projected runtime replica resources, so samples no
  longer need their own Docker log/stats providers once they project runtime
  containers with standard runtime metadata.
- Control Plane `DefineResources(...)` and `DefineInitialTemplate(...)` now use
  a Control Plane resource-definition context that extends graph resource
  authoring, keeps identity-provider metadata outside `ResourceDefinition` and
  `ResourceTemplate` interchange, and keeps `.Declare(...)` as the manual
  provider-backed resource declaration escape hatch. See ADR-20260630-001.
- Terminology, domain, architecture, and resource-model docs now define a
  network topology overlay that can be shown in both the Resource graph and
  Environment Map, including future internet-reachability facts.
- ResourceModel tests now include merge-readiness hygiene coverage that rejects
  active solution, project, and source references to deleted legacy provider
  projects and old resource-template wrapper contracts.
- Resource model sample resource groups now use stable sample names instead of
  POC labels, and SQL database validation now describes the required graph
  server dependency without POC terminology.
- Resource template, resource definition, provider, and sample guidance now
  describe the current Resource model migration instead of presenting active
  guidance as POC-only work.
- Container app, SQL Server, DNS, Traefik/load-balancer, and generic local
  executable runtime adapters now own more of the local sample runtime
  materialization path, moving the remaining reusable bridges and descriptor
  providers out of sample projects while keeping sample-specific providers
  isolated.
- Sample smoke tests now serialize only the process/Docker-backed
  `Sample smoke tests` xUnit collection; recording-runner adapter tests remain
  parallel-safe and no longer inherit an assembly-wide parallelization lock.
- Local Docker container and SQL Server Docker runtime registrations can now
  configure their local executable orchestration descriptors in the same
  provider-owned registration call, reducing sample-specific orchestration
  wiring.

### 2026-06-29

#### Changed

- Graph-backed container app deployment descriptors now derive runtime revision
  ids from the effective container image instead of the graph resource
  revision, so replica-only updates reconcile as same-revision scale changes
  and keep the existing replica group/routing boundary stable.
- ResourceDefinition apply reconciliation for graph-backed container apps now
  describes and applies an internal orchestrator deployment when a deployment
  applier is available, instead of invoking direct image or replica runtime
  update operations.
- ResourceDefinition apply reconciliation for graph-backed container apps now
  applies generated deployments through the Resource Manager deployment
  coordinator, preserving deployment records, deployment locking, and previous
  replica-group lookup for incremental scale and image changes.
- Graph-backed container app deployment reconciliation now lazily resolves the
  Resource Manager store and deployment coordinator during post-commit apply,
  avoiding startup-time dependency cycles in combined hosts that expose graph
  resources as Control Plane procedure providers.
- Graph-backed container app service stop now tears down service routing before
  removing replicas, so the ReplicatedContainerHealth sample removes the
  `cloudshell-replicated-health-api-ingress` container when the resource stops
  while still keeping ingress stable during image rollout and scale changes.
- Start-triggered resource deployments now run the same post-apply cleanup path
  as image and replica updates, allowing deployment-capable providers to retire
  superseded replica groups after the new deployment revision is applied.
- Post-apply deployment cleanup now runs through a shared Control Plane
  coordinator used by start, image-update, and replica-update deployment
  flows, keeping cleanup events, warnings, and retired replica group teardown
  behavior consistent across entry points.
- Successful orchestrator deployments now stamp materialized replica slot
  state into the replica-group reconciliation store and remove stale
  same-resource slot states on scale-in, giving the Environment view a normal
  desired-slot baseline before liveness repair observations arrive.
- Replica-group reconciliation now honors the active replica group's failure
  threshold and maximum repair-attempt policy, deferring repair until enough
  unhealthy observations arrive and emitting exhausted repair state instead of
  repeatedly invoking provider repair operations.
- Container app replicated ingress configuration, start/update, and stop
  handling now lives in a focused `ContainerApplicationIngressOperations`
  boundary used by runtime service execution and service preparation, instead
  of being duplicated inside the shared application runtime coordinator.
- Container app replica Docker `run` command construction now lives in a
  focused `ContainerApplicationContainerRunCommandFactory`, keeping container
  command translation separate from runtime process tracking, readiness, and
  lifecycle coordination.
- The combined development host now installs Resource model reference
  providers and graph Resource Manager integration by default instead of
  loading the legacy Applications, Configuration, and Docker provider
  extensions.
- Configuration and secrets sidecar services now own their small file-contract
  DTOs directly, graph-backed samples no longer reference the legacy
  Configuration or Docker provider projects, and the old Applications,
  Configuration, and Docker provider projects have been removed from the active
  solution build while their folders remain as migration inventory.
- Resource model provider guidance now records the provider/runtime
  adapter boundary in ADR-20260629-002: providers own resource semantics and
  call focused adapter interfaces, while hosts, samples, or default runtime
  packages register concrete process, Docker, filesystem, networking, sidecar,
  or orchestration implementations.
- The refactoring tracker now records the Resource model package family as the
  successor to the old provider model after the old provider model was removed.
- The old Applications, Configuration, and Docker provider implementation
  folders and their excluded legacy tests have been removed after active hosts,
  samples, services, solution files, and tests moved to the Resource model
  reference-provider stack.
- README, programmatic resource docs, and application resource docs now point
  at graph-backed ResourceDefinition reference providers instead of the deleted
  legacy provider packages.
- `CloudShell.sln` has been removed in favor of `CloudShell.slnx`; workflow
  docs and repository-root discovery helpers now use the `.slnx` solution
  file.
- The former `CloudShell.ResourceDefinitions*` package family has been renamed
  to `CloudShell.ResourceModel*`, keeping `ResourceDefinition` as the resource
  intent contract name while removing the POC package label.
- The Resource graph and runtime separation proposal file now matches the
  current proposal title, and the migration tracker records
  `CloudShell.Providers.DockerCompose` as retained because it integrates
  through the orchestrator boundary rather than the deleted old resource
  provider model.
- Resource template apply now uses an explicit `ResourceTemplateApplyRequest`
  with `CreateOrUpdate`, `UpdateExisting`, and `CreateOnly` modes, and graph
  apply coverage verifies provider validation rejects without mutation while
  runtime reconcilers run only after accepted state is committed.
- The Resource model Control Plane bridge now lives under
  `CloudShell.ControlPlane.ResourceModel`, and the ported built-in providers
  now live under `CloudShell.ControlPlane.Providers` with their Resource
  Manager UI in `CloudShell.ControlPlane.Providers.UI`; the transitional
  `ReferenceProviders` package family has been removed.
- The combined development host now installs the default built-in Resource
  model provider catalog and graph bridge through
  `UseBuiltInResourceModelProviders(...)` on the Control Plane builder,
  keeping provider package composition behind a single registration seam while
  still allowing hosts to configure Configuration Store and Secrets Vault
  runtime sidecars.
- Hosting registration now separates split and combined host seams:
  UI-only hosts use `AddCloudShellUi()`, Control Plane hosts use
  `AddCloudShellControlPlane()`, and combined hosts use `AddCloudShell()` plus
  the matching combined `UseCloudShellAsync()` and `MapCloudShell(...)`
  methods.
- Hosting composition tests now lock the split-host boundary by verifying that
  UI-only registration does not install Control Plane services, while combined
  registration composes both CloudShell UI and Control Plane services.
- ResourceTemplate apply for graph-backed container apps now tears down
  retired replica groups returned by deployment reconciliation, so image
  updates applied through the Resource model can switch routing to the new
  replica group and then clean up superseded replicas.
- ApplicationTopology sample smoke assertions now match the ResourceDefinition
  model for ad-hoc volumes and name mappings instead of expecting the old
  storage-wrapper resource projection.
- Container app deployments now carry an explicit replica-group definition
  with a revision-aware replica template, and the default deployment applier
  treats that definition as the desired replica state when reconciling scale
  and image changes.
- Orchestrator service deployment definitions now include an internal
  service-routing binding resource that links a service endpoint, replica
  group, and optional load-balancer route or endpoint mapping by CloudShell
  resource ids, giving routing controllers an explicit contract for
  re-binding without exposing deployment artifacts through ResourceTemplate.
- Generated orchestrator service definitions now include a service-routing
  binding for each service port, and routing reconciliation providers receive
  the matching binding set in their service procedure context so future
  load-balancer controllers can rebind from explicit resource and route ids.
- Resource Model graph procedure execution now forwards service-routing
  binding definitions to container-app orchestrator runtime handlers, allowing
  runtime adapters and samples to react to explicit load-balancer route or
  endpoint-mapping ids instead of container-app-specific naming.
- The Environment page now includes an interactive environment state map,
  using the same zoomable graph interaction pattern as the Resource graph while
  projecting resources, orchestrator service boundaries, replica groups,
  routing artifacts, and significant environment relationships.
- The environment state map now groups runtime state by orchestration service
  boundary, nests replica groups and replica resources inside those services,
  and renders container-app-managed services as service groups with an attached
  managed-resource card instead of as separate container app nodes.
- CloudShell terminology now defines the host environment, realized model,
  Resource model, Runtime model, Resource graph, Environment Map, and
  environment artifacts as the canonical terms for the managed environment, its
  resource-focused subset, and its fuller runtime/orchestration view. See
  ADR-20260629-001.
- Runtime model projection for the Environment page now lives in a
  focused Resource Manager projection class with explicit artifact metadata for
  resources, orchestration services, replica groups, replicas, routing
  bindings, runtime revisions, and source resource ownership.
- ADR, proposal, and refactoring docs now use Resource model and Runtime model
  as the canonical names, document the Resource Manager deployment coordinator
  as the internal graph-backed apply boundary, and update template guidance
  around `ResourceTemplate` envelopes containing `ResourceDefinition` entries.
- Resource templates now use the ResourceDefinition-native public manager
  contract: `IResourceTemplateManager` exports and applies `ResourceTemplate`
  values directly, the Control Plane API/client use `/resource-templates/*`,
  and the old `ResourceGroupTemplate`, `ResourceTemplateDefinition`,
  `IResourceTemplateProvider`, and provider-owned template serializer path has
  been removed.
- Resource Manager deployment apply now treats replacement replica groups as
  an explicit controller path: it prepares the target group, materializes new
  replicas, applies replacement routing according to policy, and leaves
  previous replica-group retirement to post-apply cleanup. The
  ReplicatedContainerHealth sample runtime now applies image updates by
  replacing desired replicas without removing ingress, and replica scaling
  keeps retained replicas running.
- ResourceDefinition graph apply now supports post-commit runtime
  reconciliation hooks, and container-app image or replica changes applied
  through ResourceDefinition templates now execute the same runtime
  reconciliation operations as explicit image and replica commands.
- Graph-backed container apps now describe an internal orchestrator deployment
  with a service and replica-group definition through the Resource Manager
  bridge, and ControlPlane deployment provider resolution now honors the
  graph bridge provider id for deployment and service procedure boundaries.
- The Resource Manager graph bridge now exposes a generic orchestrator service
  execution hook, with graph-backed container apps delegating deployment
  prepare, materialization, and scale-in service calls to the container-app
  runtime handler so generated deployments can be driven by the default
  deployment controller.
- Graph-backed container app image and replica update commands now commit the
  desired ResourceDefinition state and request runtime reconciliation instead
  of executing runtime changes directly, allowing ControlPlane to apply the
  generated deployment through the orchestrator deployment controller.
- Container app runtimes can now opt into deployment-controller primitives for
  service preparation, per-instance materialization or removal, and routing
  reconciliation. The ReplicatedContainerHealth sample uses that path so
  generated deployments avoid hidden all-replica teardown when changing image
  or replica slots.
- Resource model graph action dispatch now keeps dependency context for
  projected operations while allowing direct action execution when optional
  referenced graph resources are missing; structural dependency diagnostics
  still block execution.
- Sample smoke tests now perform collection-level cleanup for
  ReplicatedContainerHealth runtime containers and LoadBalancer temporary host
  files with bounded Docker removal so normal failed test runs do not leave
  local runtime artifacts behind or hang on stuck Docker cleanup.
- Replica-group deployment definitions now include reconciliation policy for
  scale routing and previous-revision slot retention, and the deployment
  proposal documents both compact container-app update JSON and the normalized
  service definition JSON projection.
- Resource Definition docs now define the ARM-like authoring boundary:
  users apply resource definitions directly, while Resource Manager and the
  orchestrator create internal deployment, service, and replica-group state.
- Resource Definitions now expose `ResourceTemplate` as the graph-built
  grouping of `ResourceDefinition` entries, with a Resource Manager graph
  template service that exports from resolved graph resources and applies
  templates without provider-specific template serialization.
- The deployment proposal and roadmap now record the next internal
  container-app orchestration refinement plan: keep ResourceTemplate authoring
  separate from orchestrator deployments, add a provider-owned deployment
  planner/controller boundary, make deployment definitions the authoritative
  runtime desired state, serialize same-resource deployment applies, and track
  retained/superseded replica groups plus readiness gates explicitly.
- The container application and deployment proposals now state that a container
  app is both a Resource Manager resource and a managed workload facade: users
  operate the stable container app while Resource Manager reconciles related
  internal deployment, replica, routing, endpoint, and cleanup artifacts below
  it.
- Container app deployment description now flows through an internal
  orchestrator deployment planner that emits an explicit
  `ResourceOrchestratorDeploymentDefinition`, keeping revision-scoped replica
  group planning in one provider-owned boundary before Resource Manager applies
  the deployment.
- Resource Manager deployment apply now serializes concurrent applies for the
  same source resource, preserving parallel deployment for different resources
  while ensuring later container-app deployments resolve `BasedOnRevisionId`
  after earlier same-resource deployments finish.
- ApplicationTopology and CloudShell.ContainerHost SQL Server Docker cleanup now bounds
  container removal and terminates cancelled Docker CLI processes so host shutdown is
  not held by a stuck `docker rm -f`.
- Resource model DNS name mappings now use `belongsTo` references for their
  DNS zone, `reference` references for their target resource, and project into
  Resource Manager as DNS-zone children with target-resource metadata.

### 2026-06-28

#### Changed

- Container app deployment apply now reconciles replica routing separately
  from replica materialization: scale-out adds replicas before updating
  routing, scale-in updates routing before removing replicas, and image
  deployments route to the new revision group before retiring the old group.
  The local Docker ingress reconciler now rewrites watched routing config
  without removing a running ingress container.
- ReplicatedContainerHealth runtime status probing now uses a less fragile
  Docker inspect timeout and keeps the last stable container-app lifecycle
  state across transient probe timeouts, while still reporting mixed replica
  states as unknown.
- ApplicationTopology sample runtime values and primary endpoint settings now
  use Resource model terminology instead of graph-only labels, while keeping
  the old `Graph*` endpoint settings as compatibility fallbacks during the
  switch.
- ApplicationTopology and ProjectReference switch-readiness tests now use the
  neutral API/frontend endpoint settings for Resource model resources instead
  of configuring graph-prefixed endpoint overrides.
- LoadBalancer name-mapping reconciler coverage now uses the same stable
  Resource model identities as the switched sample instead of graph-prefixed
  fixture IDs.
- ThirdPartyIdentity setup-handler coverage now uses the same stable identity,
  provisioning, and API resource identities as the switched sample instead of
  resource-model fixture IDs.
- ThirdPartyIdentity's graph ASP.NET Core identity environment provider no
  longer depends on the old application provider options just to resolve the
  default resource identity scope.
- ThirdPartyIdentity's sample-local identity provisioning and ASP.NET Core
  identity-environment seams now use Resource model naming instead of
  graph-specific class and test names.
- Resource Model builders can now declare Resource Manager identity binding
  and provision-on-startup intent with old-builder-compatible
  `WithIdentity(...)` and `ProvisionIdentityOnStartup(...)` methods, and
  ThirdPartyIdentity now uses that surface for its API resource.
- SettingsAndSecrets and ApplicationTopology now also declare API identity
  binding and provision-on-startup intent directly on their Resource Model
  builders, leaving Resource Manager declarations focused on provider
  registration and permission grants.
- SQL Server sample runtime bridges and smoke-test guards now use defaults
  owned by the SQL reference provider boundary instead of reading SQL runtime
  constants from the old application provider extension class.
- ReplicatedContainerHealth runtime monitoring now owns its Docker stats
  parsing helper locally instead of depending on the old application provider
  metrics helper.
- CloudShell.ContainerHost no longer carries the unused old resource-builder
  sample helper after moving the sample declarations to `DefineResources(...)`.
- Resource Model builders can now register Resource Manager permission grants
  and host-level identity providers, allowing SettingsAndSecrets,
  ThirdPartyIdentity, and ApplicationTopology to remove old
  `cloudShell.Resources(...).Declare(...)` blocks in favor of
  Resource Model builder metadata.
- Resource Model builder overloads that accept another resource builder now
  infer typed `ResourceReference` metadata from the target builder for
  startup dependencies, project references, service/name-mapping targets, and
  load-balancer backend routes. Samples now prefer the builder-based overloads
  instead of repeating resource type ids at call sites.
- ResourceDefinition JSON examples now use stable sample resource identities
  and explicit typed `ResourceReference` metadata where authors would otherwise
  have to infer relationship, type, and provider information.
- ASP.NET Core project ResourceDefinition environment variables now use a
  human-authored map shape keyed by environment variable name, with values that
  can be literals, configuration-entry references, or secret references. The
  Resource Manager bridge resolves referenced values when the project resource
  starts, while `configuration` remains a separate general resource
  configuration channel.
- Added native ASP.NET Core project Resource Model builder environment variable
  authoring through `WithEnvironmentVariable(...)`, plus provider-owned convenience
  methods for service discovery, HTTP health checks, and HTTP liveness/probe
  declarations, and moved ProjectReference plus SettingsAndSecrets sample
  declarations onto those APIs.
- Added concept-compatible Resource Model builder endpoint convenience methods for
  ASP.NET Core projects, container applications, and SQL Server resources so
  common HTTP, HTTPS, TCP, and health-check declarations no longer need to
  hand-author raw endpoint request or health-check payloads.
- Resource Manager host integration now automatically declares resources
  defined through `DefineResources(...)` and `DefineInitialTemplate(...)`,
  with Resource Model builder metadata helpers for resource groups and autostart policy.
  ProjectReference, ReplicatedContainerHealth, HostVirtualNetwork,
  CloudShell.ContainerHost, ContainerAppDeployment, LoadBalancer, and
  SplitHosting no longer need redundant `cloudShell.Resources(...).Declare(...)`
  blocks for graph resources.
- ReplicatedContainerHealth Docker smoke coverage now verifies that started
  graph container-app replicas are projected through Resource Manager child
  resources and shown as occupied slots in the Scale and replicas view, both
  before and after graph-backed replica scaling.
- Added native Resource Model builder configuration authoring through
  `WithConfiguration(sectionName, value)`, writing to the ResourceDefinition
  `configuration` channel separately from resource environment variables.
- Added bridge-owned Resource Model identity convenience helpers for
  `IResourceDefinitionBuilder`: `Identity(...)`, `Principal(...)`, and
  `IdentityClientId(...)`, and updated graph-backed samples to use the helper
  instead of hand-formatting resource identity client ids.
- Documented the Resource Model builder API layering direction: core builders
  stay aligned with Resource model concepts, while Aspire-like and old-builder
  convenience shapes should start as extension methods until provider ports
  prove they belong in the shared builder surface.
- Resource Model sample declarations now omit explicit resource ids by default
  and use name-first builders plus the host `IResourceIdConvention`; the
  temporary Resource Manager bridge can declare a built graph resource from
  its builder while keeping the old `Resources(...)` seam isolated until the
  switch is complete.
- Documented resource-id and naming conventions as deferred cleanup after the
  provider switch, so the current `resourceTypeId:name` convention stays a POC
  bridge rather than a settled public naming design.
- Resource Model builders now resolve omitted resource ids through an
  `IResourceIdConvention`. The default host convention preserves the existing
  `resourceTypeId:name` ids, while built graphs/deployments carry the resolved
  ids so provider APIs and references can use Aspire-like name-first builder
  declarations.
- SplitHosting Resource Definitions projection now uses the stable
  `cloudshell.network:split-sample` identity and "Split Sample Network" display name
  instead of temporary `graph-` sample naming.
- HostVirtualNetwork Resource Definitions projection now uses stable sample
  identities such as `cloudshell.hostNetworking.local:host-local`,
  `application.dotnet-app:vnet-api`, and `cloudshell.virtualNetwork:sample-vnet`, and
  its public sample setting is now `HostVirtualNetwork:VirtualNetworkPort`.
- CloudShell.ContainerHost Resource Definitions projection now uses stable
  sample identities such as `cloudshell.storage:local`,
  `cloudshell.volume:sql-data`, and `application.sql-server:sql-server`, and
  its SQL runtime bridge now creates `cloudshell-container-host-sql-server`.
- ContainerAppDeployment now uses only Resource Definitions-backed resources
  with stable sample identities (`docker.host:sample`,
  `docker.container:sample-registry`, and
  `application.container-app:sample-api`), removes the old `GraphOnly`
  comparison seam, and renames its opt-in registry runtime toggle to
  `ContainerAppDeployment:EnableDockerRuntime`.
- ProjectReference now uses only Resource Definitions-backed ASP.NET Core
  project resources with stable sample identities
  (`application.dotnet-app:project-reference-api` and
  `application.dotnet-app:project-reference-frontend`) and removes
  the old `GraphOnly` comparison seam plus old application-provider records.
- SettingsAndSecrets now uses only Resource Definitions-backed Configuration
  Store, Secrets Vault, and ASP.NET Core project resources with stable sample
  identities (`configuration.store:sample-app`, `secrets.vault:sample-app`,
  and `application.dotnet-app:settings-secrets-api`) and removes the
  old `GraphOnly` comparison seam plus old application/configuration/secrets
  provider records.
- ThirdPartyIdentity now uses only Resource Definitions-backed identity
  provisioning, Configuration Store, and ASP.NET Core project resources with
  stable sample identities (`cloudshell.identity-provisioning:keycloak`,
  `configuration.store:third-party-identity`, and
  `application.dotnet-app:keycloak-provisioned-api`) and removes the
  old `GraphOnly` comparison seam plus old application/configuration provider
  records.
- LoadBalancer now uses only Resource Definitions-backed Docker host,
  container-app, load-balancer, DNS-zone, and name-mapping resources with
  stable sample identities such as `docker.host:sample-host`,
  `application.container-app:api`, `cloudshell.loadBalancer:public`, and
  `cloudshell.dnsZone:cloudshell-local`, and removes the old `GraphOnly` comparison seam plus
  old Docker/application/load-balancer/DNS provider records.
- ReplicatedContainerHealth now uses only Resource Definitions-backed Docker
  host and container-app resources with stable sample identities
  (`docker.host:sample` and `application.container-app:api`), removes the old
  `GraphOnly` comparison seam plus old application/Docker provider records,
  and keeps the sample-local Docker runtime bridge as the active runtime path.
- ApplicationTopology now uses only Resource Definitions-backed storage,
  volume, SQL Server/database, Configuration Store, Secrets Vault,
  host-configuration source, API, frontend, and local DNS resources with
  stable sample identities such as
  `application.sql-server:application-topology-sql-server` and
  `application.dotnet-app:application-topology-api`. The old
  side-by-side comparison setting, old workload records, old SQL Resource
  Manager bridge, and graph-prefixed sample names were removed while the
  sample-local SQL Docker runtime and SQL credential endpoint seams remain
  active.
- Local container application graph samples now use
  `AddLocalContainerApplicationResourceTypes(...)` to register the paired
  container app and Docker host resource types while keeping runtime handlers
  and extra provider types explicit per sample.
- Storage-backed SQL graph samples now use
  `AddStorageBackedSqlServerResourceTypes(...)` to register storage,
  CloudShell volume, and SQL Server resource types together while keeping SQL
  database children and runtime handlers explicit per sample.
- The supported sample host launch matrix now assigns a free graph SQL Server
  port for CloudShell.ContainerHost so switch-readiness startup does not
  depend on the sample's default SQL port being unused.
- The supported sample host launch matrix now launches the LoadBalancer sample
  with Traefik runtime management disabled and a temporary local-hosts file so
  the generic graph projection gate does not require Docker or host-file
  writes.
- The supported sample host launch matrix now cleans known graph runtime
  artifacts before launching each graph-default sample as well as after it
  exits, so interrupted runs do not leave stale containers that affect the
  next switch-readiness run.
- LoadBalancer switch-readiness cleanup now removes temporary local-hosts
  files created by generic sample launches.
- Switch-readiness sample coverage now verifies that the graph-only default
  settings cover the same supported samples as the launch matrix.
- The supported sample host launch matrix now rejects known old-provider
  resource IDs for graph-default samples, making accidental fallback to legacy
  resource records visible in the generic switch-readiness gate.
- Switch-readiness sample launch setup, cleanup, and legacy-record checks now
  share the same sample-name resolver so the graph-default test gate has one
  source of truth for supported samples.
- ASP.NET Core project, Configuration Store, and Secrets Vault provider READMEs
  now include `ResourceDefinition` interchange examples that show service
  discovery references and keep configuration/secret values out of graph
  attributes.
- Storage, CloudShell Volume, and SQL Server provider READMEs now include
  `ResourceDefinition` interchange examples for the storage-backed SQL chain,
  including typed storage dependencies, volume mounts, and declared database
  configuration.
- LoadBalancer provider documentation now uses the current
  `ResourceDefinition` interchange keys in its example.
- Documentation-structure validation tests were removed from the POC track so
  switch readiness focuses on runtime/provider behavior. Provider docs remain
  working status notes that should be updated as seams are removed and deferred
  work is identified.
- SplitHosting has switched to graph-only projection: the old persisted
  `cloudshell.network:split-sample` comparison record, `SplitHosting:GraphOnly` setting,
  and host-code branch were removed, leaving the split Control Plane sample as
  a remote-client projection gate for graph-backed resources.
- HostVirtualNetwork has switched to graph-backed resources only: the old
  application-provider registration, legacy host-network/API/virtual-network
  records, `HostVirtualNetwork:GraphOnly` setting, and legacy virtual-network
  port setting were removed while the sample-local endpoint-mapping bridge
  remains the runtime integration seam to replace later.
- CloudShell.ContainerHost has switched to graph-backed resources only: the
  old application-provider registration, legacy storage/volume/SQL records,
  and `ContainerHost:GraphOnly` setting were removed while the sample-local SQL
  Docker bridge remains the runtime integration seam to replace later.
- Resource graph provider helper coverage now verifies grouped registration
  seams include both change-apply and definition-apply providers, not only type
  providers.
- Graph-default samples now use the builder-level
  `UseResourceGraphIntegration(...)` seam to register generic graph
  services, current graph-provider Resource Manager projections, and the
  graph procedure provider. Resource type providers and runtime handlers
  remain explicit per sample.
- Graph-default samples now use a shared
  `AddReferenceProviderResourceManagerIntegration(...)` seam to compose
  reference-provider Resource Manager projections with the graph procedure
  provider. Individual resource type registrations and runtime handlers remain
  explicit so provider-specific switch discrepancies stay visible.
- CloudShell.ContainerHost now projects its graph-backed SQL Server resource
  into the Resource Manager orchestration catalog with control-plane-scoped
  lifetime metadata. A Docker smoke test verifies that a graceful host
  shutdown removes the graph SQL container through the existing host-scoped
  shutdown service, matching the old provider model for programmatically
  declared resources.
- ApplicationTopology graph-only mode now projects its sample-local graph SQL
  Docker runtime into the Resource Manager orchestration catalog with
  control-plane-scoped lifetime metadata. A focused Docker smoke test verifies
  graceful host shutdown removes the graph SQL container without declaring the
  old SQL resource.
- ApplicationTopology graph-only SQL now declares explicit graph-backed
  storage and volume resources for SQL data. The sample-local Docker bridge
  resolves that graph shape, creates the storage-backed host directory, and
  bind-mounts it into the SQL Server container before startup.
- ApplicationTopology now declares the graph SQL backing storage through the
  Resource Manager bridge as well, so graph-only projection shows the full
  storage -> volume -> SQL Server -> database chain without relying on Docker.
- ReplicatedContainerHealth graph-only Docker smoke coverage now treats the
  app-owned ingress container as part of the runtime cleanup contract, verifying
  graph stop removes it alongside graph-owned replica containers.
- ThirdPartyIdentity graph-only Docker smoke coverage now verifies the
  generated Keycloak compose project is removed after the graph-only workload
  path completes, including compose-managed containers and networks.
- ContainerAppDeployment now projects its opt-in graph registry Docker runtime
  into the Resource Manager orchestration catalog with control-plane-scoped
  lifetime metadata, and Docker smoke coverage verifies graceful host shutdown
  removes the graph registry container without old Docker provider records.
- LoadBalancer graph-only smoke coverage now verifies the old DNS
  name-mapping resource records are absent while graph name mappings are
  projected and reconciled through the graph runtime bridge.
- The supported sample host launch matrix now cleans known graph runtime
  artifacts for ContainerAppDeployment, ReplicatedContainerHealth, and
  ThirdPartyIdentity after each host run, reducing stale Docker state while
  validating graph-default sample startup.
- The supported sample host launch matrix now verifies that graph-default
  sample hosts project at least one Resource Manager resource through the
  Control Plane resources API instead of treating a 200 response as enough.
- The supported sample host launch matrix now includes the SplitHosting
  Control Plane resources API, using the sample's client-credentials flow so
  the graph projection gate also covers the protected split-hosting API path.
- The supported sample host launch matrix now uses a longer readiness window
  than focused smoke tests so cold sample host startup and local persistence
  initialization do not hide graph-default projection regressions.
- Graph-backed container app resources can now light up the provider-owned
  Scale and replicas Resource Manager tab by resource type id in graph-only
  samples without registering the legacy application providers. The proposal
  records the broader capability/attribute-driven Shell UI selection model as
  future work.
- Graph-only samples can now register graph-safe application Resource Manager
  UI metadata for ASP.NET Core project, executable, SQL Server, and container
  app resource types without registering the legacy application providers.
  Generated views get stable display names, icons, endpoint descriptors, and
  probe defaults while old application edit pages remain provider-specific.
- Resource Graph provider ports now use shared graph-model capability IDs for
  common capabilities and distinguish provider type expectations from
  instance-level runtime activation. ASP.NET Core project, container app,
  Configuration Store, Secrets Vault, Docker container, and graph-only replica
  projections activate monitoring/log-source capabilities where the current
  runtime bridge can back the Resource Manager UI, with tests covering process
  and Docker stats snapshots.
- Executable application graph resources now activate runtime monitoring
  through the programmatic builder and project process monitoring snapshots
  through the Resource Manager bridge. Stop/restart, log streaming, endpoint,
  template, and UI registration parity remain documented switch-over gaps.

### 2026-06-27

#### Changed

- ThirdPartyIdentity now declares graph-backed Configuration Store and ASP.NET
  Core project resources for its protected workload shape. Projection coverage
  verifies the graph settings endpoint/count summary, graph API endpoint,
  typed dependency, provider-owned configuration reference, and Resource
  Manager-declared graph API identity. The graph API now binds to the graph
  Keycloak identity provider definition instead of the old provider definition,
  and Docker smoke coverage now starts the graph Configuration Store plus
  graph API and verifies the graph API can read protected configuration with a
  Keycloak-issued resource identity token.
- ThirdPartyIdentity now has an opt-in graph-only mode that omits the old
  application/configuration provider registrations and old workload resource
  records while keeping Resource Manager-owned identity provider declarations
  and graph runtime integrations.
- ThirdPartyIdentity graph-only mode now has Docker smoke coverage for the
  Keycloak-protected runtime path. The test executes graph identity-provider
  setup, starts only the graph Configuration Store and graph ASP.NET Core API,
  verifies the old identity/application/configuration resource records are
  absent, and confirms the graph API can read protected graph configuration
  with a Keycloak-issued resource identity token.
- CloudShell.ContainerHost now wires its graph-backed SQL Server resource to a
  sample-local Docker runtime bridge. The bridge resolves the mounted
  CloudShell volume and storage parent from the graph, creates the
  storage-backed host directory, and starts/restarts SQL Server with the bind
  mount while leaving generalized storage/runtime materialization deferred.
- CloudShell.ContainerHost graph SQL runtime now has Docker smoke coverage for
  start, restart, stop, storage-backed volume directory creation, and container
  cleanup through Resource Manager. The sample-local Docker bridge also removes
  Docker's failed-created container and retries once when a newly-created bind
  mount path is not immediately visible to the Docker daemon.
- The Resource Graph proposal now records the builder direction: keep the core
  programmatic declaration API aligned with CloudShell's old builder pattern
  for migration, and add Aspire-like extension methods only as compatibility
  conveniences over CloudShell Resource Graph semantics.
- Configuration Store graph runtime options now support external
  `Authentication:ServiceBearer` settings so provider-owned runtime services
  can validate non-built-in bearer tokens without using the old configuration
  provider aggregate.
- ASP.NET Core graph project startup now composes provider-local runtime
  environment providers before launching a project. Service discovery is the
  default provider, and the ThirdPartyIdentity sample adds a sample-local
  adapter that derives graph API identity credential variables from Resource
  Manager declarations and the existing Keycloak credential provider.
- ASP.NET Core graph project startup now matches the old provider's local
  process semantics for non-interactive `dotnet watch`, rude-edit restart
  environment, and non-hot-reload build-before-run with `dotnet run
  --no-build`.
- Executable application graph startup now honors provider command
  configuration for process arguments and working directory, and can fall back
  to the configured executable path when the path is supplied through the
  interchange configuration payload.
- ReplicatedContainerHealth now has an opt-in graph-only declaration mode that
  skips old application/Docker provider registrations and omits
  `application:api` plus `docker.host:sample`, proving the graph-backed Docker host
  and container-app projection without old provider records.
- ReplicatedContainerHealth graph-only mode now wires the graph-backed
  container app to a sample-local Docker bridge that publishes the API image,
  starts/removes graph-owned replica containers, and restarts them when graph
  image or replica attributes are applied.
- ReplicatedContainerHealth graph-only container app state now projects from
  Docker inspection of the graph-owned replica containers, returning running
  only when all expected replicas are running and stopped when all are absent
  or stopped.
- ReplicatedContainerHealth graph-only image and replica updates now have
  Docker smoke coverage, and graph-only replica cleanup removes a bounded range
  of graph-owned replica containers so scale-down does not leave stale
  higher-ordinal replicas running.
- ReplicatedContainerHealth graph-only Docker smoke coverage now refreshes the
  graph container app health summary and verifies the graph-declared HTTP
  health and liveness checks evaluate as healthy after start and scale-down.
- ReplicatedContainerHealth graph-only mode now contributes provider-projected
  replica container log sources for the graph container app, and smoke coverage
  verifies the source list follows the graph replica count after scale-down.
- ReplicatedContainerHealth graph-only log sources now read Docker logs from
  graph-owned replica containers through the sample command runner, parse
  timestamped JSON console output, and smoke-test log reads without depending
  on the old application-provider runtime.
- ReplicatedContainerHealth graph-only mode now projects hidden runtime
  replica resources from accepted graph state through a sample-local
  `IResourceProvider` adapter, publishes probe-only ports for each replica,
  and smoke-tests runtime-scope health aggregation without storing runtime
  observations in the graph.
- ReplicatedContainerHealth graph-only startup now creates a sample-owned
  Traefik ingress container for the stable app endpoint instead of publishing
  the first replica directly on the app port. The graph-only container app is
  also registered as a Control Plane-scoped runtime workload so host shutdown
  dispatches its Stop action and removes graph-owned ingress and replica
  containers.
- ReplicatedContainerHealth graph-only container app startup now sweeps the
  app-owned ingress container and graph-owned replicas when replica or ingress
  creation fails, keeping failed starts from leaving partially materialized
  runtime containers behind.
- ReplicatedContainerHealth graph-only replica containers now run with Docker
  `--rm`, matching the old control-plane-scoped container app runtime behavior
  while retaining explicit cleanup for running graph-owned containers.
- Control Plane API routes now disable antiforgery at the API group boundary so
  non-browser clients and sample runtime containers can POST health refresh and
  runtime ingestion requests without browser antiforgery tokens.
- ReplicatedContainerHealth graph-only replica containers now receive the
  projected runtime replica resource ID, OpenTelemetry service name, and
  telemetry scope attributes in their runtime environment. Focused coverage
  verifies the Docker command wiring, and smoke coverage binds the sample host
  to a Docker-reachable address so graph-only containers can ingest live trace
  spans and metric points under the projected runtime replica resource ID.
- ReplicatedContainerHealth graph-only hidden replica resources now advertise
  Resource Manager logs, traces, metrics, service name, and runtime telemetry
  scope metadata so the projected runtime resource matches the telemetry it
  emits.
- ReplicatedContainerHealth now records the remaining hidden runtime replica
  telemetry-tab parity gap: generated details pages still need
  runtime-resource-aware health refresh behavior so inherited health checks do
  not block trace/metric rendering.
- ReplicatedContainerHealth now documents its temporary switch seams, and
  graph-only state projection uses bounded, cached Docker inspection so normal
  Resource Manager rendering does not depend on a responsive Docker daemon.
- ReplicatedContainerHealth graph-only Resource Manager rendering no longer
  probes health while the graph container app is stopped or unknown, treats
  lifecycle-less graph dependencies as already available for dependency
  auto-start, and avoids sync-context deadlocks when graph-backed providers
  synchronously bridge Resource Graph snapshots into Resource Manager.
- ReplicatedContainerHealth graph-only Docker smoke coverage now waits for
  runtime-scope health aggregation to converge instead of treating the first
  full health refresh as final, and sample GET timeout diagnostics now include
  captured host output for runtime-route failures.
- ReplicatedContainerHealth now defaults to graph-only mode for the sample
  host. Side-by-side smoke coverage explicitly opts back into the old
  application/Docker provider path so it remains a comparison baseline rather
  than the default runtime path.
- ApplicationTopology now defaults to graph-only mode for the sample host.
  Side-by-side and old SQL runtime smoke coverage explicitly opts back into the
  old application/configuration/secrets provider path so it remains comparison
  coverage while the graph-backed workload becomes the default path.
- ThirdPartyIdentity now defaults to graph-only mode for the sample host.
  Side-by-side identity/configuration/application smoke coverage explicitly
  opts back into the old provider path so the Keycloak-protected graph
  Configuration Store and graph ASP.NET Core API path is the default.
- ApplicationTopology, ThirdPartyIdentity, and ReplicatedContainerHealth
  Docker-backed graph-only smoke tests now rely on the sample appsettings
  defaults instead of forcing `GraphOnly=true`, so those heavier switch gates
  validate the same default path used by local sample runs.
- Sample hosts that now default to graph-only also use `true` as the code
  fallback for their `GraphOnly` configuration setting, keeping explicit
  `GraphOnly=false` as the old-provider comparison path instead of making the
  old path the implicit fallback when configuration is absent.
- SettingsAndSecrets now defaults to graph-only mode for the sample host.
  Side-by-side smoke coverage explicitly opts back into the old
  application/configuration/secrets provider path so the graph Configuration
  Store, graph Secrets Vault, and graph ASP.NET Core API path is the default.
- ProjectReference now defaults to graph-only mode for the sample host.
  Side-by-side observability and UI smoke coverage explicitly opts back into
  the old application provider path so the graph ASP.NET Core project
  discovery path is the default.
- HostVirtualNetwork now defaults to graph-only mode for the sample host.
  Side-by-side projection coverage explicitly opts back into the old
  application-provider host networking path so graph endpoint-mapping
  reconciliation is the default path.
- LoadBalancer now defaults to graph-only mode for the sample host.
  Side-by-side Traefik/DNS projection coverage explicitly opts back into the
  old Docker/application/load-balancer provider path so graph route generation
  and graph DNS publishing are the default path.
- The Resource Manager host integration now exposes `DefineResources(...)` for
  Aspire-compatible in-memory resource declarations and
  `DefineInitialTemplate(...)` for seed-like resource template declarations with
  name, environment, and metadata, both backed by
  `ResourceGraphBuilder`; samples use `DefineResources(...)` for
  programmatic in-memory graph declarations while template-ready hosts can
  switch the same builder block to `DefineInitialTemplate(...)`.
- SplitHosting, ProjectReference, ContainerAppDeployment, ThirdPartyIdentity,
  ReplicatedContainerHealth, LoadBalancer, SettingsAndSecrets,
  ApplicationTopology, HostVirtualNetwork, and CloudShell.ContainerHost now
  define their graph-backed sample resources through `DefineResources(...)`
  and provider-owned builders instead of manually registering raw graph state.
  Provider-managed read-only count summaries are projected into graph state
  instead of authored into `ResourceDefinition` values.
- LoadBalancer graph resources now declare entrypoint and route payloads
  through provider-owned complex shapes and builder methods. The LoadBalancer
  sample wires the graph `applyLoadBalancerConfiguration` operation to a
  sample-local Traefik adapter that translates graph-declared routes into the
  existing Traefik provider context before delegating to the provider-owned
  configuration writer. Resource Manager graph projections now expose
  load-balancer frontends, endpoint mappings, and route collections from those
  graph payloads, and action dispatch now prefers the graph bridge provider
  for resources carrying bridge-provider metadata so legacy providers do not
  intercept overlapping operation IDs.
- DNS zone graph reconcile integrations now receive the same
  `ResourceProjectionExecutionContext` used to resolve the operation, allowing
  provider-owned reconciler implementations to inspect sibling graph resources
  such as declared name mappings without putting name-publishing behavior in
  the graph model itself.
- HostVirtualNetwork now has an opt-in graph-only mode that omits the old
  application-provider registration plus old local-host networking, target API,
  and virtual-network resource records while keeping the graph endpoint-mapping
  runtime bridge active through the Control Plane local-host endpoint
  provisioner.
- SplitHosting now defaults its Control Plane host to graph-only mode, omitting
  the old persisted network record while keeping the remote UI and Control
  Plane API graph resource projection path covered.
- ApplicationTopology now declares a graph host-configuration source, giving
  the `configuration.host` provider sample coverage for source metadata,
  provider-managed entry-count projection, and inspect action shape without
  exposing host configuration values in graph state.
- The LoadBalancer sample now declares side-by-side graph-backed DNS zone and
  name-mapping resources that target the graph-backed load balancer frontend,
  extending the networking POC coverage from route projection into declarative
  host-name mapping shape while leaving DNS publishing runtime integration
  deferred.
- The LoadBalancer sample now wires graph DNS-zone `reconcileNameMappings`
  through a sample-local bridge that translates resolved graph name mappings
  into the existing `INamePublishingProvider` contract. Smoke coverage writes
  graph-backed `app.cloudshell.local` and `api.cloudshell.local` entries to a
  temporary hosts file through the Control Plane action path.
- The LoadBalancer sample now has an opt-in graph-only mode that omits the old
  Docker, application, load-balancer, DNS-zone, and name-mapping resource
  records while keeping graph Traefik configuration and graph DNS publishing
  smoke coverage active through the sample-local runtime bridges.
- The ContainerAppDeployment sample now defaults to graph-only mode, omitting
  the old Docker, registry-container, and application resource records plus
  old provider registrations while keeping graph image and replica update API
  coverage active through a sample-local graph-state bridge. The side-by-side
  comparison smoke test explicitly opts back into the old provider path.
- ContainerAppDeployment graph-only Docker smoke coverage now enables the
  sample-local graph registry materializer, starts the graph registry
  container, verifies the registry `/v2/` endpoint, stops the graph resource,
  and asserts Docker cleanup without declaring the old registry resource.
- ContainerAppDeployment graph registry status projection now uses a bounded,
  cached Docker inspect probe so enabling the graph Docker materializer does
  not block Resource Manager rendering when Docker is slow to answer.
- CloudShell.ContainerHost now defaults to graph-only mode, omitting the old
  application-provider storage, volume, and SQL Server resource records plus
  the old application provider registration while keeping graph SQL Docker
  lifecycle coverage active through the sample-local bridge.
- ProjectReference now has an opt-in graph-only mode that omits the old
  application-provider project records and registration while keeping graph
  ASP.NET Core project startup and graph-to-graph service discovery coverage.
- SettingsAndSecrets now has an opt-in graph-only mode that omits the old
  application, configuration, and secrets provider registrations plus old
  workload records while keeping graph Configuration Store, Secrets Vault, API,
  identity grant, and graph service-discovery coverage.
- Virtual network graph resources can now carry endpoint contracts, endpoint
  address mappings, and source-to-target endpoint mapping payloads. The
  HostVirtualNetwork sample declares the graph public ingress mapping through
  provider-owned builder methods and verifies the Resource Manager projection
  beside the legacy virtual-network resource.
- Network and host-network graph reconcile integrations now receive the
  `ResourceProjectionExecutionContext` used to resolve the operation, matching
  the DNS reconcile seam and giving future runtime implementations access to
  graph-scoped endpoint mapping targets without putting runtime behavior into
  the graph model.
- The HostVirtualNetwork sample now wires the graph virtual-network
  `reconcileEndpointMappings` operation to a sample-local runtime bridge. The
  bridge projects graph resources through the Resource Manager endpoint
  projection providers, adapts the graph local-host provider identity to the
  existing local-host networking provisioner contract, and verifies the
  handoff with a recording provisioner so normal tests do not bind host ports.
- HostVirtualNetwork sample ports are configurable for smoke tests, and the
  graph runtime bridge is now covered end to end by starting the graph ASP.NET
  Core API, executing the graph virtual-network reconcile action through the
  Control Plane API, and reaching the API health endpoint through the graph
  public ingress.

### 2026-06-26

#### Changed

- ContainerAppDeployment graph container-app runtime behavior now goes through
  an explicit sample-local bridge contract. The current bridge still delegates
  image, replica, lifecycle, and state operations to the old
  `application:sample-api` runtime app while durable graph container-app
  materialization remains deferred.
- ThirdPartyIdentity graph identity setup now goes through an explicit
  sample-local bridge contract. The current bridge still delegates to the
  attached Resource Manager identity provider setup service, but the graph
  operation handler no longer owns that runtime lookup directly.
- ReplicatedContainerHealth graph container-app runtime behavior now goes
  through an explicit sample-local bridge contract. The current bridge still
  delegates to the old `application:api` runtime app, but the graph handler no
  longer depends directly on the old application-provider services and focused
  tests cover the replaceable seam.
- Graph-backed container app start, restart, image-update, and replica-update
  operations now delegate through an injected provider-owned runtime handler
  seam, keeping runtime orchestration outside the Resource Graph while leaving
  the default POC behavior no-op.
- ReplicatedContainerHealth now wires the graph container-app lifecycle seam to
  a sample-local runtime adapter that starts and restarts the existing
  `application:api` runtime app, projects graph container-app state from that
  runtime app, and Docker smoke coverage verifies the graph start/restart
  actions publish the replicated API health endpoint.
- Graph-backed container app Resource Manager state can now project through
  the provider-owned runtime handler seam and bridge state provider, and
  ReplicatedContainerHealth Docker smoke coverage verifies graph stop removes
  the revision-scoped runtime containers created by graph start.
- ReplicatedContainerHealth Docker smoke coverage now also verifies graph
  restart recreates the revision-scoped runtime containers instead of only
  checking that the health endpoint comes back.
- Container app lifecycle service descriptions now preserve active
  revision-scoped replica names when an environment revision is active, so
  stop/restart actions target the same runtime containers that start
  materialized.
- ApplicationTopology SQL-inclusive Docker smoke coverage now verifies graph
  SQL start creates the SQL container, graph SQL restart recreates it, and
  graph SQL stop removes it through the sample-local runtime adapter.
- ApplicationTopology now has deterministic coverage for the graph SQL Server
  runtime adapter, verifying start/stop/restart delegation into the existing
  SQL Server runtime resource and cached graph status projection without
  requiring Docker.
- Resource Manager details now route Resource Model bridge resources through
  generated Resource Manager views instead of old provider-specific tabs that
  require old provider records, and ApplicationTopology smoke coverage verifies
  graph-backed API, SQL Server, Configuration Store, and Secrets Vault pages
  render without leaking stored secret values.
- ThirdPartyIdentity now declares its side-by-side graph identity provisioning
  resource through the provider-owned `ResourceGraphBuilder`
  identity builder instead of raw graph state, keeping the sample on the same
  programmatic authoring path as provider tests.
- Graph-backed Docker container lifecycle operations now delegate through an
  injected provider-owned runtime handler seam with status-aware action
  availability, keeping real Docker materialization outside the graph model.
- ContainerAppDeployment now carries an opt-in sample-local graph Docker
  container runtime materializer for the graph registry container, while the
  default sample path keeps the materializer disabled so normal projection
  smoke coverage does not shell out to Docker during Resource Manager state
  projection.
- The ContainerAppDeployment graph Docker registry materializer now uses an
  injectable sample-local Docker command runner, with deterministic tests for
  status projection and lifecycle command construction.
- Resource Model graph bridge resources that project `container.image.update`
  can now satisfy the Resource Manager image update API by applying the image
  and requested replica attributes into the graph before executing the graph
  operation runtime seam. ContainerAppDeployment smoke coverage now updates
  the graph-backed container app through the same deployment API as the old
  sample app.
- Resource Model graph bridge resources that project `container.image.update`
  can now satisfy the Resource Manager replica update API by applying the
  requested replica count into the graph before executing the same container
  app runtime seam. ContainerAppDeployment smoke coverage now scales the
  graph-backed container app through the existing replicas API.
- ContainerAppDeployment now wires the graph container-app runtime seam to a
  sample-local adapter over the existing `application:sample-api` runtime path,
  so graph image and replica updates are applied to both graph state and the
  running sample resource model.
- ContainerAppDeployment now has deterministic coverage for the graph
  container-app runtime adapter, verifying status projection and
  lifecycle/image/replica delegation into the existing runtime app resource
  without starting Docker. The Resource Graph proposal now clarifies that
  non-lifecycle operations are exposed through CloudShell UI only when an
  explicit Resource Manager UI integration chooses to surface them.
- Container app replica updates now have their own graph operation
  (`container.replicas.update`) and runtime-handler method, so direct scale
  requests no longer reuse the image-update operation seam.
- ApplicationTopology now has an opt-in graph-only declaration mode that
  declares workload resources through the Resource Model bridge, retargets the
  local DNS mapping to the graph frontend, and keeps the old provider packages
  only as temporary runtime bridge dependencies while the switch progresses.
- ApplicationTopology graph SQL lifecycle handling now depends on a
  sample-local runtime bridge contract, isolating the temporary old SQL
  Resource Manager resource delegation behind a replaceable switch seam.
- ApplicationTopology graph-only mode now wires that SQL bridge to a
  sample-local Docker-backed graph SQL runtime implementation, so graph SQL
  lifecycle operations no longer require the old SQL resource declaration in
  that mode.
- ApplicationTopology Docker smoke coverage now verifies graph-only mode can
  start graph SQL, create the graph database, and run the graph API/frontend
  `/database` and `/upstream` paths without declaring the old SQL resource.
- ApplicationTopology graph-only mode no longer registers the old application,
  configuration, or secrets provider implementations; side-by-side mode keeps
  them registered for comparison and remaining bridge coverage.
- ReplicatedContainerHealth smoke coverage now verifies the graph-backed
  container app can scale through the existing replicas API and delegates the
  accepted graph replica count into the runtime app declaration.
- ContainerAppDeployment now declares its graph Docker host, registry
  container, and container app through provider-owned graph builders instead
  of raw graph state dictionaries.
- ReplicatedContainerHealth now exposes a sample-local ResourceDefinition
  overlay endpoint for the graph container image, and smoke coverage verifies
  that executing the graph `container.image.update` operation delegates the
  accepted graph image into the existing runtime app configuration.
- Provider README guidance now treats concrete `ResourceDefinition` examples
  as feedback on whether the interchange format is suitable for deployments,
  templates, imports, exports, and external tooling.
- Added a Resource Definition Structure document that records the common
  interchange shape for references, attributes, endpoint requests, endpoint
  mappings, health/liveness checks, volumes, log sources, and operations while
  the provider ports refine the API.
- The Resource Definition Structure document now clarifies the implicit
  root/common contract, class/type definition inheritance, and how a
  `ResourceDefinition` can be either a full resource rendition or an
  incremental update overlay.
- The Resource Definition Structure document now treats deployment definitions
  as a future higher-level artifact and, for the POC, describes deployment
  inputs as groupings of `ResourceDefinition` values.
- Graph-backed resources can now be exported through the existing resource
  group template API as JSON `resource-definition.v1` payloads, giving the POC
  an API feedback path for the `ResourceDefinition` interchange shape.
- Graph-backed `resource-definition.v1` template payloads can now be imported
  through the Resource Manager template bridge, which delegates creation to
  the graph apply path and registers the imported graph resource into the
  requested resource group.
- Control Plane coverage now verifies that importing a resource group template
  containing a graph `ResourceDefinition` creates a graph-backed Resource
  Manager resource and registration through the existing template API,
  including startup dependency remapping between imported graph resources.
- Graph-backed template import now preserves typed `ResourceReference`
  metadata when the Resource Manager template container remaps startup
  dependency keys to concrete resource ids.
- Resource definition docs now clarify that capabilities can contribute
  attribute definitions and validation rules for the graph state they need.
- Resource definition docs now clarify that direct resource capability payloads
  remain valid, while resources that inherit capabilities usually author
  capability-defined values through qualified attributes.
- Resource definition docs now clarify that future deployment and template
  container names remain open, while their resource payloads should stay based
  on `ResourceDefinition` instead of parallel resource-state models.
- Applying `ResourceDefinition` overlays now resolves existing graph resources
  by explicit `resourceId` first, then by `typeId` plus `name` when no
  `resourceId` is supplied. Existing resource identity fields stay stable, and
  rename attempts through an overlay are rejected until the model has an
  explicit rename/change-identity operation.
- Resource model operation projections now receive the current resolved
  resource scope, and SQL database ensure-created handlers receive both the
  database resource and its resolved owning SQL Server resource.
- ApplicationTopology now registers a sample-local graph SQL database
  ensure-created handler that uses the resolved graph SQL Server endpoint and
  host configuration for administrator credentials, keeping secrets out of
  graph state while proving the provider-owned runtime hook.
- ApplicationTopology API SQL access now reads the target SQL Server resource
  name from configuration, allowing the old-provider API path and graph-backed
  API path to declare different SQL service-discovery targets.
- ApplicationTopology now declares a built-in resource identity for the
  graph-backed API resource and grants it read/write access to the graph SQL
  Server resource, preparing the graph SQL credential runtime slice.
- ApplicationTopology now maps a graph SQL credential endpoint that validates
  graph resource identity grants, creates SQL login/user access, and lets the
  graph-backed API exercise `/database` against the graph SQL Server target in
  the Docker-backed smoke path.
- ApplicationTopology Docker smoke coverage now starts the graph-backed
  frontend and verifies its `/upstream` path through the graph API, graph
  settings, and graph SQL credential flow.
- ApplicationTopology graph-backed Configuration Store and Secrets Vault
  resources now use separate provider-owned runtime service endpoints, seeded
  graph runtime data, Resource Manager-declared graph API identity grants, and
  smoke coverage for starting the backing services and reading entries/secrets
  through the new provider runtime path.
- ApplicationTopology graph-backed API now loads its settings and secret flag
  through the CloudShell Configuration Store and Secrets Vault client
  integrations derived from `project.references`, removing direct graph API
  environment-value injection for those values.
- ApplicationTopology topology smoke coverage now uses explicit graph
  Configuration Store and Secrets Vault runtime endpoints and starts those
  graph backing services before the graph API, keeping the broader sample
  test aligned with the new provider-backed runtime path.
- SQL Server graph resources now declare start, stop, and restart operations
  through an injected provider-owned runtime handler seam, with Resource
  Manager state projection ready for hosts or samples to plug in actual SQL
  runtime behavior.
- ApplicationTopology now wires that SQL Server graph lifecycle seam to a
  sample-local runtime adapter, so starting the graph SQL Server resource can
  drive the existing SQL Server runtime path and project cached graph SQL
  lifecycle state before graph API/database smoke coverage runs; the same
  smoke path now restarts and stops SQL through the graph action boundary.
- Container Application graph resources now declare a stop operation through
  the same runtime handler seam as start/restart, and ReplicatedContainerHealth
  smoke coverage verifies graph stop delegates to the existing runtime app and
  projects stopped state.
- The Resource Graph proposal now clarifies that selected samples should
  become runnable through graph-backed providers, with adapters used only as
  temporary bridges into focused Control Plane or Resource Manager services.
- Resource Manager graph operation execution now preserves successful
  provider diagnostics in the returned procedure message, so runtime-backed
  operations such as ThirdPartyIdentity Keycloak setup expose their provider
  result through the existing action API.
- Resource Graph programmatic authoring now starts with a manual
  `ResourceGraphBuilder` and a provider-owned Network builder that
  emits `ResourceDefinition` and `ResourceTemplate` values for the
  same apply pipeline used by interchange documents.
- Resource Graph programmatic builders now share common resource id, display
  name, dependency, and attribute emission, and Configuration Store plus
  Secrets Vault have provider-owned builders for endpoint declarations without
  storing entry or secret values in graph attributes.
- Storage and CloudShell Volume now have provider-owned Resource Graph
  builders, including typed storage references, and the storage provider
  integration tests now use builders instead of raw ResourceDefinition
  dictionaries.
- SQL Server and SQL Database now have provider-owned Resource Graph builders,
  including declared database configuration, volume mount capability payloads,
  and typed server dependencies, and SQL provider tests now use those builders.
- Resource Graph provider porting guidance now treats provider-owned manual
  builders as part of the porting contract, and Container Host, Docker Host,
  and Container Application have builders covering host dependencies, endpoint
  requests, replicas, image settings, and volume mount payloads.
- Executable Application and ASP.NET Core Project now have provider-owned
  Resource Graph builders covering command/project settings, endpoint
  requests, environment variables, service-discovery references, volume mounts,
  and health-check payloads, and their provider tests now use those builders.
- Identity Provisioning now has a provider-owned Resource Graph builder
  covering provider identity and provider-kind attributes, and the identity
  provider test now uses that builder.
- Service, DNS Zone, and Name Mapping now have provider-owned Resource Graph
  builders for code-first exposure definitions, and the exposure provider tests
  now use those builders for target, network, DNS-zone, and name-mapping
  dependencies.
- Docker Container and Local Volume now have provider-owned Resource Graph
  builders, and the Docker container plus executable deployment provider tests
  now use those builders.
- Load Balancer and Host Configuration Source now have provider-owned Resource
  Graph builders, and their provider tests now use those builders.

#### Fixed

- Replica aggregate liveness no longer reports a parent application as stopped
  from transient no-response checks, and Resource Manager suppresses stale
  liveness failure banners when the current resource state no longer matches
  the activity event.
- Container app stop now removes replicated project container instances and
  clears the parent application runtime state, preventing stopped replicas from
  remaining as discovered Docker resources in the current environment.

### 2026-06-25

#### Changed

- The Resource model proposal has been reframed as the Resource Graph
  and Runtime Separation proposal, making the graph/configuration contract,
  `ResourceDefinition` interchange role, and Control Plane runtime boundary
  explicit for the POC.
- SettingsAndSecrets smoke coverage now exercises graph-backed Configuration
  Store and Secrets Vault inspect operations through Resource Manager action
  links, proving those reference providers are projected and dispatched beyond
  endpoint and count-summary projection.
- Graph-backed Configuration Store and Secrets Vault reference providers now
  declare `/healthz` health and liveness checks on their projected service
  endpoints, with Resource Manager integration coverage confirming those checks
  stay declarative graph data.
- Graph-backed Configuration Store and Secrets Vault resources now expose
  start, stop, and restart operations backed by provider-local process
  controllers that run the existing service web apps, with SettingsAndSecrets
  smoke coverage proving backing-service startup and health/liveness refresh.
- SettingsAndSecrets now seeds provider-owned graph-backed Configuration Store
  entries and Secrets Vault secrets into the backing services, grants the
  sample API identity access to those graph resources, and verifies the API can
  read configuration and secrets through the graph-backed endpoints.
- SettingsAndSecrets now also declares and starts a graph-backed ASP.NET Core
  API resource that consumes the graph-backed Configuration Store and Secrets
  Vault services, proving a side-by-side graph-backed app/settings/secrets
  vertical slice.
- The SettingsAndSecrets graph-backed API now declares typed startup
  dependencies on the graph-backed Configuration Store and Secrets Vault
  resources, keeping the projected Resource Manager dependency view aligned
  with the graph.
- SettingsAndSecrets smoke coverage now refreshes Resource Manager health for
  the graph-backed API resource, proving its graph-declared health probe is
  evaluated through the projected endpoint.
- ASP.NET Core graph resources now get Resource Manager state and endpoint
  projection from the reference-provider bridge package, removing the
  SettingsAndSecrets sample-local projection implementations.
- ProjectReference now uses the same reference-provider bridge package for
  graph-backed ASP.NET Core state and endpoint projection, leaving only its
  sample-specific observability/log integrations local to the sample.
- ASP.NET Core graph observability and process-output log projection now live
  in the reference-provider bridge package, removing the remaining
  ProjectReference sample-local Resource Manager bridge implementations.
- SettingsAndSecrets now gives the graph-backed ASP.NET Core API its own
  Resource Manager-declared identity and scoped graph settings/secrets grants,
  so the graph-backed runtime path no longer reuses the legacy API identity.
- SettingsAndSecrets smoke coverage now verifies that the Resource Manager
  declaration identity is projected onto the graph-backed API resource and
  reports provisioned status through the normal identity endpoint.
- ProjectReference now includes a graph-backed ASP.NET Core frontend that uses
  Aspire-style service-discovery configuration to call the graph-backed API,
  proving graph project resources can compose with each other at runtime.
- SQL Server graph resources now declare typed `sqlserver.endpointRequests`
  values using the shared networking endpoint shape, and ASP.NET Core graph
  project service discovery can derive `services__...` variables from explicit
  SQL Server `project.references` without using `DependsOn` for discovery.
- SQL Server graph endpoint requests now project through the reference-provider
  Resource Manager bridge as endpoint contracts and concrete network mappings,
  giving SQL graph resources the same endpoint surface used by service
  discovery.
- ApplicationTopology-inspired graph coverage now gives the ASP.NET Core API
  explicit `project.references` for SQL Server, Configuration Store, and Secrets
  Vault service discovery while keeping `DependsOn` focused on startup
  ordering.
- ApplicationTopology now declares side-by-side graph-backed storage, SQL
  Server/database, Configuration Store, Secrets Vault, and ASP.NET Core API
  resources in the sample host, with smoke coverage verifying their Resource
  Manager projection and graph dependency/discovery shape.
- HostVirtualNetwork now declares side-by-side graph-backed local host
  networking, ASP.NET Core target API, and virtual-network resources in the
  sample host, with smoke coverage verifying their Resource Manager projection
  and typed graph dependency shape.
- LoadBalancer now declares side-by-side graph-backed Docker host,
  container-app target, and load-balancer resources in the sample host, with
  smoke coverage verifying Resource Manager projection, typed graph
  dependencies, and load-balancer count/operation shape while the old Traefik
  path still proves runtime materialization.
- ContainerAppDeployment now declares side-by-side graph-backed Docker host,
  registry container, and container-app resources in the sample host, with
  smoke coverage verifying Resource Manager projection, registry attributes,
  and typed graph dependencies while the old deployment API path still owns
  runtime image updates.
- ReplicatedContainerHealth now declares side-by-side graph-backed Docker host
  and replicated container-app resources in the sample host, with smoke
  coverage verifying Resource Manager projection, replica-count attributes,
  endpoint projection, health/liveness capability declarations, and typed graph
  dependencies while the old runtime path still owns replica materialization
  and telemetry.
- Container application graph resources now support `container.endpointRequests`
  using the shared networking endpoint request shape, plus Resource Manager
  endpoint and endpoint-network-mapping projection.
- ContainerHost now declares side-by-side graph-backed storage, volume, and SQL
  Server resources in the sample host, with service-level coverage verifying
  Resource Manager projection, storage/volume attributes, typed storage
  dependency, and SQL Server volume-consumer capability.
- SplitHosting now exposes a graph-backed network resource from the split
  Control Plane host, with smoke coverage verifying that the separate UI host
  and remote Control Plane API see it alongside the old persisted network.
- ThirdPartyIdentity now declares a side-by-side graph-backed Keycloak
  identity-provisioning resource, with non-Docker smoke coverage verifying
  Resource Manager projection and setup operation shape while the Docker-backed
  sample path still owns real Keycloak provisioning.
- ASP.NET Core graph resources now derive CloudShell Configuration Store and
  Secrets Vault client environment from explicit graph references, allowing the
  SettingsAndSecrets graph-backed API to consume graph-backed settings and
  secrets without duplicating those variables in the resource declaration.
- ThirdPartyIdentity now attaches a graph-specific Keycloak identity provider
  definition to the graph-backed identity provisioning resource, with a
  sample-local graph setup adapter that delegates execution to the existing
  Resource Manager identity setup service.
- Graph-backed identity provisioning resources now have an optional
  `identity.providerId` attribute so runtime integrations can attach setup
  behavior to a Resource Manager identity provider without auto-declaring a
  duplicate provisioning resource.
- ApplicationTopology now includes a side-by-side graph-backed frontend project
  paired with the graph-backed API project, using separate configurable graph
  endpoints, runtime-ready absolute project paths, health/liveness declarations,
  and `project.serviceDiscoveryName` plus `project.references` for frontend to
  API service discovery. Smoke coverage now starts those graph-backed projects
  and verifies graph API settings plus frontend-to-API discovery through the
  intentional failure route without requiring graph SQL materialization.
- The Resource Graph proposal now records that programmatic builders over the
  new declaration model are deferred authoring work that may be generated,
  partially generated, or reused by UI flows after provider ports stabilize.
- The Resource Graph proposal now documents the lifecycle of porting tests,
  distinguishing temporary old/new parity tests from graph-contract tests,
  runtime seam tests, and smoke tests that should be simplified after a sample
  switches fully to graph-backed providers.
- Ported Resource Definitions reference providers now keep provider-local
  `README.md` files that summarize the provider purpose, ported POC behavior,
  runtime seams, and remaining work before the old provider path can be turned
  off.
- ASP.NET Core graph project startup now derives Aspire-style service-discovery
  environment variables from provider-owned graph references, target endpoint
  request attributes, and an optional provider-owned `project.serviceDiscoveryName`.
  It emits aliases for the configured service-discovery name, resource name,
  and resource id to match the existing application-provider behavior.
- Service discovery documentation now calls out that graph-backed ASP.NET Core
  project resources use provider-owned `project.references`, while `DependsOn`
  remains startup ordering.
- ASP.NET Core project graph validation now checks provider-owned service
  references for missing targets and expected resource type mismatches without
  treating those references as startup dependencies.
- ASP.NET Core graph project startup can now derive service-discovery
  environment variables from referenced graph Configuration Store and Secrets
  Vault endpoint attributes, keeping those endpoint shapes provider-owned.
- SettingsAndSecrets now proves that the graph-backed ASP.NET Core API can call
  the graph-backed Configuration Store and Secrets Vault through service
  discovery derived from `project.references`.
- Configuration Store and Secrets Vault graph provider registration now accepts
  provider-owned runtime options, letting SettingsAndSecrets configure backing
  service projects and seeded runtime data through the provider boundary.
- Configuration Store and Secrets Vault graph inspect operations now have
  default runtime-backed inspectors that report configured entry/secret counts
  without exposing values.
- ProjectReference smoke coverage now verifies logs plus health/liveness
  refresh for both graph-backed ASP.NET Core project resources.
- ProjectReference documentation and the resource graph proposal now describe
  the current ASP.NET Core graph runtime-state projection path instead of the
  earlier `Unknown`-state restart gap.
- Docker container reference resources now mark `endpoints.count` as read-only
  provider-projected state, so deployment definitions cannot author endpoint
  counts while resolved Resource projections still expose the default count.
- ResourceDefinition rendering and validation now treat read-only attributes as
  outside the interchange document surface: read-only Resource state can be
  resolved, but authored and rendered ResourceDefinition attributes omit it.
- Configuration store, host configuration source, load balancer, and Secrets
  Vault reference providers now mark count attributes as read-only provider
  facts instead of ResourceDefinition-authored desired state.
- Resource attributes now carry `ResourceAttributeMutability`, allowing the
  POC to mark read-only count attributes as provider-managed while preserving
  `ReadOnly` as the caller-write enforcement rule.
- Resource change apply now permits provider apply results to update read-only
  attributes only when the resolved attribute is provider-managed, and keeps
  those accepted provider-managed values out of rendered ResourceDefinition
  interchange output.
- ResourceDefinition filtering now uses effective class/type attribute
  metadata, so provider-managed read-only values are omitted even when the
  attribute has no default value in the resolved projection.
- Resource graph references can now declare an expected resource type, and
  graph resolution reports a diagnostic when a resource-ID reference resolves
  to a resource with a different `ResourceTypeId`.
- Provider-produced graph dependencies now preserve typed reference diagnostics
  during dependency-closure resolution, and the volume-consumer dependency
  provider emits expected local-volume references.
- Resource Manager bridge projections now use graph-reference resolution for
  provider-produced dependencies, keeping missing staged dependencies visible
  while filtering and diagnosing existing targets with the wrong resource type.
- Resource Manager bridge reference resolution now binds capability and
  operation projections only for successfully resolved references, while still
  returning wrong-type targets for diagnostics and debugging.
- Resource Manager bridge dependency projection now derives dependency IDs and
  typed-reference diagnostics from the same graph-reference resolution pass.
- Resource Manager bridge operation availability and execution now block on
  typed graph-reference mismatches, without turning broader dependency
  validation into procedure policy.
- Graph dependency resolution now lets provider-produced typed references
  refine older untyped dependency declarations for the same resource ID.
- The executable application start operation now delegates runtime-facing start
  behavior to an injected provider-owned process runtime controller by default,
  with tests for missing command diagnostics and no-op controller overrides for
  unit-level bridge dispatch.
- The Resource model now includes a serializer-neutral `logs.sources`
  capability payload for graph-declared log-source metadata, and executable
  application plus ASP.NET Core project providers project their default console
  source into Resource Manager `ResourceLogSource` metadata while leaving log
  read/stream sessions in Control Plane providers.
- The Resource model now includes a serializer-neutral `health.checks`
  capability payload for graph-declared HTTP health and liveness probes, and
  Resource Manager bridge projections map those declarations to
  `ResourceHealthCheck` plus the derived `liveness` capability while leaving
  polling, snapshots, degradation, and recovery policy in Control Plane.
- The ProjectReference sample graph-backed ASP.NET Core project resource now
  declares `/health` and `/alive` through the Resource model `health.checks`
  payload, and the sample smoke test verifies it appears in Resource Manager's
  health inventory.
- Resource Manager bridge projections can now accept a provider-owned endpoint
  projection resolver, and the ProjectReference graph-backed ASP.NET Core
  project maps its typed endpoint request into Resource Manager endpoint and
  endpoint-network-mapping projections.
- Resource Manager bridge services can now compose registered endpoint
  projection providers from DI, letting hosts and provider packages own
  endpoint mapping logic without passing provider-specific lambdas into graph
  provider registration.
- Resource Manager bridge projections can now accept provider-owned
  observability resolvers, and bridge services can compose registered
  observability providers from DI so runtime integrations can declare
  Resource Manager logs, traces, and metrics support for graph resources
  without making that provider-specific behavior part of the generic graph
  model.
- The ASP.NET Core project reference provider now declares and projects a
  `stop` lifecycle operation, and the provider-owned process runtime controller
  can stop tracked graph-backed project processes through the Resource Manager
  bridge.
- ASP.NET Core project lifecycle operation projections now use provider-owned
  runtime status to expose state-sensitive execution availability: stopped
  projects can start, and running projects can stop or restart.
- The ProjectReference sample smoke test now stops the graph-backed ASP.NET
  Core project through the Control Plane action API and verifies the Resource
  Manager projection reports the stopped state.
- The ProjectReference sample now exposes a sample-local ResourceDefinition
  apply seam for the graph-backed ASP.NET Core project, and its smoke test
  verifies a running graph resource can commit a configuration change while
  returning the provider-owned restart-required diagnostic.
- Configuration Store and Secrets Vault reference providers now have a
  companion Resource Manager bridge package that projects their endpoint
  attributes into Resource Manager endpoints and endpoint-network mappings,
  with SettingsAndSecrets-inspired graph coverage.
- The Resource model proposal now includes a sample-driven provider migration
  tracker covering ProjectReference, SettingsAndSecrets, ApplicationTopology,
  ContainerAppDeployment, HostVirtualNetwork, and LoadBalancer as the next
  lenses for deciding provider ports.
- Configuration Store, Host Configuration Source, and Secrets Vault reference
  providers now use explicit `*.entries.count` read-only attributes for
  provider-projected service entry summaries, while keeping actual entries and
  secret values in provider/runtime state.
- SettingsAndSecrets now declares side-by-side graph-backed Configuration
  Store and Secrets Vault resources that project Resource Manager endpoints and
  count summaries without replacing the existing runtime providers.
- The graph-backed ASP.NET Core project runtime now retains a bounded
  provider-local process output buffer, and the ProjectReference sample adapts
  that output into a Control Plane `ILogProvider` so graph-declared log sources
  can be read through the existing log-source API after Resource Manager starts
  the project.
- The ProjectReference sample smoke test now refreshes health for the
  graph-backed ASP.NET Core project through the Control Plane API and verifies
  that graph-declared health and liveness probes evaluate through the projected
  Resource Manager endpoint mapping.
- The ASP.NET Core project reference provider now has a provider-local
  `project.environmentVariables` complex attribute, allowing graph-backed
  project resources to apply non-secret process environment variables without
  extracting a shared application-resource toolkit prematurely.
- The ProjectReference sample smoke test now verifies that the graph-backed
  ASP.NET Core project emits Control Plane metric points through the
  provider-local environment variables declared on its graph resource.
- The ProjectReference sample smoke test now verifies that the graph-backed
  ASP.NET Core project emits Control Plane trace spans through the same
  provider-local environment-variable seam.
- The ProjectReference sample smoke test now verifies that the graph-backed
  ASP.NET Core project renders through the Resource Manager details page and
  inline logs, traces, metrics, and health tabs.
- The Resource model proposal now defers source-generated programmatic
  builders and resolved resource projection wrappers until after the ASP.NET
  Core Resource Manager integration proves the basic services path.
- The Resource model proposal now records the executable provider port finding
  that command-shape attributes such as executable arguments and working
  directory should be added intentionally when needed instead of copying the old
  application definition record wholesale.
- The Resource model proposal now records log-source declarations as a next
  POC concept to pull into the graph model as provider-owned metadata or
  capability-shaped complex values, while keeping log reads, streams, and
  sessions in Control Plane `ILogProvider` implementations.
- The Resource model proposal now records health checks and liveness as the
  next fundamental service concepts after log sources, with graph declarations
  feeding orchestrator and Control Plane services while polling, snapshots,
  degradation policy, and recovery decisions remain Control Plane-owned.
- ASP.NET Core project start/restart operations now use a provider-owned
  process runtime controller by default, keeping runtime execution behind the
  new provider seam without adapting old application-provider concepts into the
  Resource model.
- ASP.NET Core project process runtime command construction now lives in a
  provider-local command factory with focused tests for graph-backed project
  path, arguments, hot-reload, and Resource model environment variables.
- ASP.NET Core project process runtime command construction now honors the
  graph-backed `project.useLaunchSettings` attribute by passing
  `--no-launch-profile` when launch settings are disabled.
- The ASP.NET Core project process runtime controller now cleans up tracked
  child processes when the DI container or host disposes the provider service.
- Resource model integration tests now prove the graph-backed ASP.NET
  Core project provider can start the ProjectReference API and reach its
  `/health` endpoint through provider-owned runtime behavior.
- The ProjectReference sample now registers a graph-backed ASP.NET Core
  project resource through the Resource model bridge provider, giving the POC a
  concrete host path for starting a project resource through the new provider
  model.
- Resource Manager bridge projections now mark graph resources with lifecycle
  operations as `Unknown` lifecycle state, allowing registered graph-backed
  resources to dispatch Start through the graph procedure provider.
- Resource Manager bridge projections can now accept an optional runtime-state
  resolver, preserving `null` as the neutral no-status case while allowing
  runtime adapters to project observed graph resource state for actions such
  as Restart.
- Resource Manager bridge services can now compose registered graph
  runtime-state providers, letting hosts supply observed Resource Manager
  state through DI without storing runtime status in graph resource records.
- The ASP.NET Core project process runtime now exposes provider-local runtime
  status, and the ProjectReference sample adapts that status into the Resource
  Manager bridge so graph-backed project resources can project running/stopped
  lifecycle state without persisting process status in the graph.
- The Resource model proposal now tracks a value-state naming cleanup:
  `Undefined` should mean no attribute definition exists, while a defined
  attribute with no value remains a separate unset/absent state.
- The Resource model proposal now clarifies that an unset defined attribute can
  represent no projected status value, while `Unknown` is an explicit projected
  value for resources that participate in a status surface.
- Resource attribute resolution now distinguishes defined/unset attributes
  from undefined/custom attributes, and Resource Manager bridge projections
  omit unset attributes from concrete id/string attribute maps.
- Name mapping reference providers now declare provider-managed
  `nameMapping.materializationStatus` as a defined-but-unset attribute, proving
  status slots can exist without projecting `Unknown` or a Resource Manager
  string attribute when no status is available.
- The Resource model proposal now records the POC objective that existing
  providers are behavioral references, while the new model should resolve old
  inconsistencies through consistent graph attributes, provider-owned
  capabilities/operations, apply hooks, and Resource Manager dispatch.
- The Resource model proposal now tracks future cleanup work for redundant
  resolved-model concepts, old-provider adapter leakage, graph lifecycle-state
  projection, premature graph context/transaction APIs, and compatibility
  bridge layers that do not fit the new provider seams.
- The Resource model proposal now records the revised POC plan and progress
  tracker, focusing on one graph-backed ASP.NET Core project replacement path
  before broad provider porting continues.
- The Resource model proposal now records the POC objective that, after the
  ASP.NET Core provider integration works end-to-end, subsequent provider
  ports should be used to identify architectural baggage, compatibility pain,
  and model seams that do not contribute to the graph/configuration goal.
- The Resource model and proposal now describe endpoint contracts, endpoint
  requests, endpoint network mappings, and configured endpoint mappings as
  runtime/networking-owned complex values that can integrate with the graph
  value system through provider-contributed shapes, while `ResourceReference`
  remains a graph-native primitive used inside those values.
- Resource definitions and resource records now carry typed
  `ResourceAttributeValue` maps, allowing complex object and collection
  attributes to serialize through ResourceDefinition, resolve through Resource
  projections, validate against complex shapes, and project into concrete CLR
  types for provider/runtime consumers while preserving scalar compatibility
  for existing provider ports.
- Resource attribute values now have small typed-value ergonomics for
  graph-native `ResourceReference` values and typed object extraction from
  attribute maps and resolved Resource attributes.
- Resource attribute definitions now expose a non-serialized `ItemShapeId`
  alias so collection attribute declarations can refer to the item shape
  without changing the persisted `valueShapeId` contract.
- Resource attribute definitions now include a `Collection(...)` factory so
  collection declarations can name `itemType` and `itemShapeId` directly while
  still serializing through the existing `valueType` and `valueShapeId` fields.
- The Resource graph resolver now accepts provider-contributed attribute value
  shape providers, and the reference networking providers register runtime-owned
  endpoint and endpoint-mapping shapes without baking endpoint into the graph
  primitive model.
- ASP.NET Core project graph resources can now declare provider-owned typed
  endpoint requests, and the process runtime derives `dotnet run --urls` from
  those requests when explicit project arguments are not supplied.
- Resource model integration coverage now starts the ProjectReference API
  from typed ASP.NET Core endpoint request attributes and verifies those complex
  attributes survive graph apply/projection without being flattened into scalar
  Resource Manager attributes.
- Resource model integration coverage now verifies the deployment flow can
  create a graph resource from a `ResourceDefinition`, then apply a changed
  `ResourceDefinition` to the existing graph resource with revision and graph
  version updates.
- The local host networking reconcile operation now delegates endpoint-mapping
  work to an injected provider-owned reconciler with a no-op POC default,
  matching the provider-integration pattern without moving runtime logic into
  the Resource model.
- The virtual-network reconcile operation now delegates endpoint-mapping work
  to an injected provider-owned reconciler with a no-op POC default, keeping
  virtual network materialization behind the provider boundary.
- The generic network reconcile operation now delegates endpoint-mapping work
  to an injected provider-owned reconciler with a no-op POC default.
- The macOS host networking reconcile operation now delegates endpoint-mapping
  work to an injected provider-owned reconciler with a no-op POC default.
- The load balancer apply-configuration operation now delegates runtime
  materialization work to an injected provider-owned applier with a no-op POC
  default.
- The DNS zone reconcile name-mappings operation now delegates runtime DNS
  materialization work to an injected provider-owned reconciler with a no-op
  POC default.
- The service reconcile operation now delegates runtime endpoint/service
  materialization work to an injected provider-owned reconciler with a no-op
  POC default.
- The local volume provision operation now delegates runtime volume
  materialization work to an injected provider-owned provisioner with a no-op
  POC default.
- The CloudShell volume provision operation now delegates storage-backed
  runtime volume materialization work to an injected provider-owned
  provisioner with a no-op POC default.
- The storage inspect operation now delegates runtime storage inspection to an
  injected provider-owned inspector with a no-op POC default.
- The Docker host inspect operation now delegates runtime Docker host
  inspection to an injected provider-owned inspector with a no-op POC default.
- The generic container host inspect operation now delegates runtime host
  inspection to an injected provider-owned inspector with a no-op POC default.
- The configuration store inspect operation now delegates runtime
  configuration inspection to an injected provider-owned inspector with a
  no-op POC default.
- The Secrets Vault inspect operation now delegates runtime vault inspection
  to an injected provider-owned inspector with a no-op POC default without
  storing secret values in the Resource graph.
- The host configuration source inspect operation now delegates runtime host
  configuration lookup to an injected provider-owned inspector with a no-op
  POC default.
- The identity provisioning setup operation now delegates runtime identity
  provider setup to an injected provider-owned handler with a no-op POC
  default.
- The SQL Server reconcile-access operation now delegates runtime database
  access reconciliation to an injected provider-owned reconciler with a no-op
  POC default, and the proposal records provider-local `Runtime/`,
  `Operations/`, and `Capabilities/` folder boundaries.
- The SQL database ensure-created operation now delegates runtime database
  materialization to an injected provider-owned creation handler with a no-op
  POC default.
- SQL Server reference-provider operation code now lives under the provider
  `Operations/` folder, keeping runtime seams under `Runtime/`.
- SQL database reference-provider operation code now lives under the provider
  `Operations/` folder, keeping database materialization seams under
  `Runtime/`.
- Host configuration source operation code now lives under `Operations/`, and
  the runtime inspector seam lives under the provider `Runtime/` folder.
- Identity provisioning operation code now lives under `Operations/`, and the
  runtime setup-handler seam lives under the provider `Runtime/` folder.
- Configuration store operation code now lives under `Operations/`, and the
  runtime inspector seam lives under the provider `Runtime/` folder.
- Secrets Vault operation code now lives under `Operations/`, and the runtime
  inspector seam lives under the provider `Runtime/` folder.
- Storage operation code now lives under `Operations/`, and the runtime
  inspector seam lives under the provider `Runtime/` folder.
- Local volume and CloudShell volume operation code now lives under
  provider-local `Operations/` folders, and their runtime provisioner seams
  live under provider-local `Runtime/` folders.
- Generic container host and Docker host operation code now lives under
  provider-local `Operations/` folders, and their runtime inspector seams live
  under provider-local `Runtime/` folders.
- Service, DNS zone, network, virtual network, host networking, and load
  balancer operation code now lives under provider-local `Operations/`
  folders, and their runtime reconcile/apply seams live under provider-local
  `Runtime/` folders.
- Executable application, ASP.NET Core project, container application, and
  Docker container operation code now lives under provider-local `Operations/`
  folders, and the executable runtime-controller seam lives under
  `ExecutableApplication/Runtime/`.
- Provider-local graph validators now live under `Validators/` folders, while
  shared capability validators remain under their shared capability boundary.
- Provider-local graph dependency providers now live under `Dependencies/`
  folders, and the proposal documents that shared capability dependency
  providers stay with their shared capability.
- Provider-owned configuration records now live under provider-local
  `Configuration/` folders.
- ASP.NET Core project start/restart operations now delegate runtime behavior
  to an injected provider-owned runtime controller with a no-op POC default.
- Resource graph records now have test coverage proving typed
  `ResourceReference` dependencies survive the record persistence projection.
- `ResourceReference` now has JSON round-trip coverage for expected resource
  type and provider metadata.
- Resource model provider integration tests now include an
  ApplicationTopology-inspired graph that composes local volume, SQL Server,
  SQL database, configuration store, Secrets Vault, and executable application
  resources through the Resource Manager bridge.
- Resource model provider integration tests now also cover an
  ApplicationTopology-inspired exposure graph across container application,
  network, service, DNS zone, and name-mapping reference providers.
- Resource model provider integration tests now cover the ApplicationTopology
  ASP.NET Core project workload shape with typed references to SQL database,
  configuration store, and Secrets Vault resources.
- Resource model provider integration tests now include a SettingsAndSecrets
  sample-inspired graph across identity provisioning, configuration store,
  Secrets Vault, and ASP.NET Core project reference providers.
- Resource Manager store projection tests now cover persisted Resource model
  records for the SettingsAndSecrets-shaped graph, proving the bridge can
  project identity, configuration, secrets, and project resources from stored
  graph records.
- Resource Manager orchestration tests now route persisted SettingsAndSecrets
  graph-record operations through the Resource model procedure bridge for
  identity setup and configuration/secrets inspection.
- Resource Manager orchestration tests now block persisted SettingsAndSecrets
  graph-record operations when a typed identity dependency resolves to the
  wrong resource type.
- Resource Manager store projection tests now report persisted
  SettingsAndSecrets graph-record diagnostics and omit invalid typed identity
  dependencies from actionable Resource Manager dependency lists.
- Resource attribute definitions now separate a small `ValueType` contract
  from complex `ValueShape` metadata, keep reusable shapes local to the owning
  class/type definition, and declare collection intent with optional min/max
  size expectations.
- Resource definition default validation now resolves locally reusable
  attribute value shapes when checking complex defaults and collection size
  expectations.
- `ResourceAttributeValue` can now map concrete CLR objects such as
  `ResourceReference` into structurally navigable attribute values and back
  again.
- The SQL database reference provider now declares `database.server` as a
  read-only, provider-managed `ResourceReference` attribute for the owning SQL
  Server relationship.
- SQL database validation now rejects caller-authored values for
  `database.server`; the current POC still uses existing `DependsOn` inputs as
  temporary validation plumbing, but not as the long-term ownership model.
- The SQL database typed wrapper now projects its owning server as a
  `belongsTo` `ResourceReference`, keeping ownership separate from startup
  dependency traversal.
- Resource references now distinguish generic `resourceId` addressing from
  `dependsOn` dependency semantics so future `belongsTo` references can be
  resolved without becoming startup dependencies.
- `ResourceReference` now has explicit `DependsOnResourceId` and
  `BelongsToResourceId` factories so the current POC qualifier is visible at
  call sites.
- Current dependency providers, Resource model tests, and Control Plane
  projection tests now use the explicit `DependsOnResourceId` factory instead
  of relying on the generic `ResourceReference` default relationship.
- The Resource model proposal now clarifies that `ResourceReference` is
  an addressing primitive that may carry a relationship qualifier in the POC,
  not a complete relationship model on its own.
- The Resource model proposal now marks service, load-balancer, and
  name-mapping target dependencies as temporary POC encodings pending concrete
  provider-specific reference requirements.
- Resource definitions now expose `StartupDependencies` and
  `StartupDependencyIds` aliases for the historical `DependsOn` record field
  so internal code can distinguish orchestrator startup metadata from broader
  references.
- The generic `ResourceReference.ResourceId` factory now requires an explicit
  qualifier instead of defaulting to `dependsOn`.
- The Resource Manager graph resource provider now projects only `dependsOn`
  references into Resource Manager dependency lists, leaving ownership
  references out of startup-order metadata.
- Resource Manager store projection tests now cover persisted Resource model
  records for an ApplicationTopology-shaped graph, proving the bridge can
  project stored graph records alongside Resource Manager registrations.
- The Resource model proposal now clarifies that versioned Resource
  graph state must map to graph primitives, while runtime-only and Control
  Plane operational state stay outside the graph unless deliberately promoted
  to provider-managed attributes.
- The Resource model proposal now clarifies that a Resource graph record
  may be stored beside the Control Plane resource record, while the resolved
  `Resource` remains a short-lived working projection over stored graph state.
- The Resource model proposal now narrows the POC scope to stored
  graph-state records and projection-on-demand, avoiding new graph context,
  session, transaction, or control-service abstractions until Resource Manager
  integration proves they are needed.
- The Resource model proposal now records the near-term POC path:
  stabilize the current model enough to port real provider behavior, and
  propose new abstractions only when provider ports expose concrete gaps.
- The Resource model proposal now clarifies that resource type providers
  are integration points that may receive injected services, but should not own
  recurring runtime tasks, watchers, polling loops, or reconciliation schedulers
  in the POC.
- The Resource model POC removed the experimental graph transaction and
  exclusive-lock APIs, keeping graph versions, change tracking, and commit
  contexts as the minimal write boundary while the proposal refocuses
  integration on custom projection from Resource Manager operational records.
- Resource model provider integration tests now include a HostVirtualNetwork
  sample-inspired graph across local host networking, virtual network, and
  ASP.NET Core project reference providers, keeping the next POC path focused
  on simpler networking resources before container app orchestration.
- Name mapping reference-provider validation now requires mappings to compose
  a DNS zone reference and a target resource reference, keeping the simpler
  networking provider path aligned with the DNS/name-mapping proposal.
- The Resource model proposal now frames the POC as a resource graph and
  configuration model: stored graph/configuration state lives in the model,
  while capabilities and operations are behavior integration points over that
  state.
- CloudShell volume reference-provider validation now requires volume
  dependencies to resolve to `cloudshell.storage` resources, keeping storage
  relationship semantics in the provider boundary instead of generic graph
  infrastructure.
- Service reference-provider validation now treats typed network dependencies
  as provider-owned graph semantics and rejects service definitions whose
  network reference resolves to a non-network resource.
- Load balancer reference-provider validation now keeps declared host/backend
  dependencies as typed `ResourceReference` entries and rejects network or
  infrastructure provider resources when they are used as backend targets.
- Resource model provider integration tests now include a ContainerHost
  sample-inspired graph across storage, CloudShell volume, and SQL Server
  reference providers, and volume-consumer graph validation now accepts both
  direct local volumes and storage-backed CloudShell volumes.
- SQL Server reference-provider coverage now includes optional typed
  container-host references, validating selected container hosts through the
  SQL Server provider boundary while leaving default/preferred host resolution
  to later Resource Manager integration.
- The Resource model proposal now records centralized versus
  distributed graph storage as a future projection concern, keeping the POC
  focused on the logical Resource model and provider integration contracts.
- Container application and SQL Server reference providers now accept typed
  Docker host references as container-host bindings when the resolved host
  advertises the required container-image capability.
- Container application reference resources now model `container.registry`,
  and integration coverage includes a ContainerAppDeployment-inspired Docker
  host, registry container, and container app graph.
- The Resource model proposal now includes a Resource model layer-stack
  diagram that separates integrations, behavior, resolved projections,
  interchange, state records, future transactions, and persistence.

### 2026-06-24

#### Changed

- The Resource model POC now includes a resource definition graph and
  deployment definition shape so proposed deployments can carry desired
  resource state before providers validate and apply it.
- The Resource model POC now includes resource definition apply planning
  so validated graphs can resolve resource type apply providers and return
  explicit definition/runtime materialization steps before mutation.
- The Resource model POC now includes a string-keyed
  `ResourceDefinitionRecord` persistence projection that rehydrates into the
  domain `ResourceDefinition` before validation and provider behavior.
- The Resource model POC now includes a record-backed in-memory resource
  state provider, proving that Resource Manager bridge projections can resolve
  from stripped `ResourceRecord` persistence data instead of storing resolved
  Resource model projections.
- The Resource model POC now has an end-to-end model flow test covering
  document serialization, persistence projection, graph validation,
  type-specific projection, capability resolution, and apply planning.
- The Resource model POC now includes graph-to-resource projection
  resolution so validated definitions can be listed as generated-style upper
  domain wrappers without deciding the final `IResourceProvider` contract.
- The Resource model POC now removes the redundant
  `ResourceDefinitionProjection` wrapper so capability providers, operation
  providers, apply planning, and typed resource wrappers operate on resolved
  `Resource` projections, while `ResourceDefinition` remains the interchange
  document applied to or rendered from resource state.
- The Resource model POC now binds projected capability and operation
  work units to their owning `Resource`, adds a `ResourceOperationResolver`,
  and exposes projected behavior through `Resource.Capabilities.Get<T>()` and
  `Resource.Operations.Get<T>()` so wrappers can resolve volume capability
  behavior and start operation behavior from the same resource projection.
- The Resource model POC now gives projected capabilities and operations
  a resource-local execution context, so they can create scoped resource
  changes from the target resource without owning graph scope or commit
  boundaries.
- Resource graph transactions now expose whether they are optimistic or
  exclusive, while projected capabilities and operations remain resource-local
  and leave graph scope, locking, apply, and commit decisions to the caller.
- The Resource model Resource Manager bridge now includes a graph resource
  resolver that resolves a resource by ID, optionally includes dependencies,
  binds registered capability and operation projections, and returns the graph
  snapshot version while leaving apply and commit policy to the caller.
- The Resource model Resource Manager bridge can now resolve a Resource
  Manager action ID to the matching Resource model operation projection,
  returning diagnostics when the operation projection is not registered instead
  of executing or owning the operation boundary.
- The Resource model Resource Manager bridge can now resolve declared
  capability IDs to registered capability projections and report diagnostics
  when the consuming boundary has not registered a capability implementation.
- The Resource model POC now documents and tests the current rule that
  capability and operation work units may perform integration logic but should
  stage direct Resource model graph changes only for their attached resource
  until a future scoped graph isolation model is defined.
- Resource model operation projections can now opt into a generic executable
  operation contract, giving Resource Manager and orchestrator integrations a
  provider-neutral way to check and invoke resolved operations.
- The Resource model Resource Manager bridge now has an explicit
  procedure-capable graph provider that can evaluate and execute Resource
  Manager actions by resolving executable Resource model operation projections,
  while keeping the read-only graph provider available separately.
- The procedure-capable Resource model bridge registration now wires the same
  scoped bridge instance as both an `IResourceProvider` and an
  `IResourceActionAvailabilityProvider`, so normal Control Plane composition
  can surface operation availability reasons without host-specific plumbing.
- Resource model bridge projections now carry bridge-provider metadata, and
  the procedure-capable bridge uses that metadata when evaluating Resource
  Manager actions so it does not claim unrelated provider resources with the
  same action IDs.
- Resource model graph service registration can now compose from
  provider-registered `ResourceClassDefinition` and `IResourceTypeProvider`
  services, while still allowing explicit host class-definition registrations
  to override provider defaults by class id.
- Resource definition validation now applies the same class-definition
  override rule as graph service composition, so duplicate class ids are
  resolved consistently before provider validation runs.
- The resource definitions reference providers now include a separate local
  volume resource type provider, proving a second provider boundary with its
  own class defaults, type defaults, validation, change apply handling, and
  apply planning.
- The Resource Manager bridge tests now apply a deployment with a local volume
  and executable application across separate provider boundaries, then project
  both resources through the Resource Manager bridge and resolve the executable
  dependency closure from the graph.
- The Resource model POC now has graph-level validators that run against
  resolved proposed graph state before commit, and the reference volume
  consumer validator rejects missing or non-volume mount targets without
  moving graph scope into the resource-local capability projection.
- Resource graph dependency resolution can now compose provider-derived graph
  dependencies with explicit `DependsOn` entries, and the reference volume
  consumer provider contributes mounted volumes to dependency closure without
  duplicating those relationships into every resource definition.
- Resource definition and state dependencies now use `ResourceReference`
  objects with relationship and addressing-mode metadata instead of raw
  resource ID strings, while the current resolver only follows `dependsOn`
  references addressed by `resourceId`.
- Resource graph dependency providers now contribute `ResourceReference`
  objects as well, keeping provider-owned graph relationships on the same
  reference model as explicit `DependsOn` entries.
- The resource graph resolver can now resolve individual `ResourceReference`
  values into projected `Resource` results and exposes followed reference
  resolutions alongside dependency-closure resources.
- The resource graph resolver also keeps direct resource-id lookup as a
  first-class path for consumers that already hold a graph resource address.
- The Resource Manager bridge can now register an in-memory graph from custom
  store records through `IResourceGraphStoreProjector<TRecord>`, proving that
  Resource Manager-owned rows can keep operational fields while persisting the
  Resource model graph payload.
- Resource Manager graph resolution now carries followed resource-reference
  resolutions alongside the resolved dependency closure, preserving the
  relationship object and target resource projection for topology consumers.
- The Resource Manager graph resolver can now resolve a `ResourceReference`
  directly and bind capability and operation projections on the resolved
  resource when the reference targets a graph resource.
- The Resource Manager graph resolver now routes direct graph resource lookup
  through the core `ResourceGraphResolver`, keeping missing-resource
  diagnostics and graph lookup behavior in one place.
- Resource Manager graph resource projection now includes provider-derived
  graph dependencies, so capability-owned relationships such as volume mounts
  can appear in projected `DependsOn` without duplicating them in every
  resource definition.
- The local volume reference provider now owns a custom
  `storage.volume.provision` operation provider and typed projection wrapper,
  proving that a second provider boundary can project and execute Resource
  model operations through the Resource Manager bridge.
- The resource definitions reference providers now include a narrow container
  application resource type with image and replica attributes, start/restart
  operation providers, a typed wrapper, and shared volume-consumer capability
  support across executable and container application providers.
- The container application reference provider now owns a typed
  `container.image.update` operation projection that stages image and replica
  attribute changes on its attached resource before the provider apply hook
  accepts or rejects the proposed state.
- The reference volume-consumer capability provider now attaches to resolved
  capability declarations instead of hard-coding the resource types that may
  consume volumes, keeping capability behavior independent from concrete
  application provider implementations.
- Capability declarations without a registered capability provider are now
  accepted as passive capability markers; registered capability providers still
  validate and attach behavior when present.
- The resource definitions reference providers now include a narrow SQL Server
  resource type with version/edition attributes, declared database
  configuration, shared volume-consumer support, a reconcile-access operation
  provider, typed wrapper, and Resource Manager bridge coverage.
- The resource definitions reference providers now include a narrow ASP.NET
  Core project resource type with project path, arguments, hot reload, and
  launch-settings attributes, shared volume-consumer support, start/restart
  operation providers, a typed wrapper, and Resource Manager bridge coverage.
- The resource definitions reference providers now include a narrow SQL
  database resource type with database attributes, server `ResourceReference`
  graph validation, an ensure-created operation provider, typed wrapper, and
  Resource Manager bridge coverage.
- The resource definitions reference providers now include a narrow container
  host resource type with host kind/endpoint/registry/default attributes,
  passive container image/build/filesystem-mount capability markers, an
  inspect operation provider, typed wrapper, and Resource Manager bridge
  coverage.
- Reference provider implementations now keep provider-owned configuration
  records and operation provider services in separate files next to the owning
  resource type provider, keeping type providers focused on definition shape,
  validation, and apply planning.
- `ResourceAttributeDefinition` now carries read-only metadata, resolved
  attributes preserve that effective flag, unset type metadata inherits the
  class-level read-only policy, and Resource model apply rejects
  caller-authored create/update changes for read-only attributes before
  dispatching to type-specific apply providers.
- The container application reference provider now validates optional
  container-host placement references declared as typed `ResourceReference`
  dependencies, and the proposal records `database.server` as the future
  structured `ResourceReference` attribute replacing
  `database.serverResourceId`.
- The resource definitions reference providers now include a narrow
  configuration store resource type with endpoint and entry-count attributes,
  an inspect operation provider, typed wrapper, and Resource Manager bridge
  coverage, proving a non-application provider boundary in the POC.
- The resource definitions reference providers now include a narrow host
  configuration source resource type with source and entry-count attributes,
  an inspect operation provider, typed wrapper, and Resource Manager bridge
  coverage without storing host configuration values in Resource model state.
- The resource definitions reference providers now include a narrow identity
  provisioning resource type with provider attributes, a passive
  identity-provisioning capability marker, a setup operation provider, typed
  wrapper, apply planning, and Resource Manager bridge coverage.
- The resource definitions reference providers now include a narrow local host
  networking resource type with host-readiness, OS, and networking-mode
  attributes, passive networking capability markers, an endpoint-mapping
  reconcile operation provider, typed wrapper, apply planning, and Resource
  Manager bridge coverage without persisting live mapping counts as graph
  attributes.
- The resource definitions reference providers now include a narrow macOS host
  networking resource type with OS-specific host networking attributes,
  passive networking capability markers, an endpoint-mapping reconcile
  operation provider, typed wrapper, apply planning, and Resource Manager
  bridge coverage while leaving platform support checks to the operational
  provider.
- The resource definitions reference providers now include a narrow Docker
  container resource type with workload, image, registry, replica, and endpoint
  count attributes, passive monitoring and log-source capability markers,
  lifecycle operation projections, typed wrapper, apply planning, and Resource
  Manager bridge coverage while leaving Docker API execution and log streaming
  to the operational provider.
- The resource definitions reference providers now include a narrow Docker
  host resource type with Docker host kind, endpoint, registry, default-host
  attributes, passive container capability markers, an inspect operation,
  typed wrapper, and Resource Manager bridge coverage.
- The resource definitions reference providers now include a narrow load
  balancer resource type with provider, host, route, entrypoint, and endpoint
  count attributes, passive networking capability markers, an
  apply-configuration operation, typed wrapper, and Resource Manager bridge
  coverage.
- The resource definitions reference providers now include a narrow network
  resource type with kind, host-readiness, and mapping-provider attributes,
  passive networking capability markers, a reconcile-endpoint-mappings
  operation, typed wrapper, and Resource Manager bridge coverage, while the
  proposal clarifies that calculated or fetched views should live on resolved
  capability members or operation plans instead of normal attributes.
- The resource definitions reference providers now include a narrow DNS Zone
  resource type with zone/provider attributes, a passive DNS-zone capability
  marker, a reconcile-name-mappings operation, typed wrapper, and Resource
  Manager bridge coverage while keeping derived record/conflict/materialization
  summaries out of normal attributes.
- The resource definitions reference providers now include a narrow name
  mapping resource type with host/endpoint/exposure attributes,
  `ResourceReference` dependencies, a passive name-mapping capability marker,
  typed wrapper, apply planning, and Resource Manager bridge projection while
  keeping derived status and DNS publishing observations out of normal
  attributes.
- The resource definitions reference providers now include a narrow storage
  resource type with provider/medium/location attributes, passive
  storage-provider and mount-provider capability markers, an inspect
  operation, typed wrapper, apply planning, and Resource Manager bridge
  coverage while keeping volume counts and runtime availability out of normal
  attributes.
- The resource definitions reference providers now include a narrow
  CloudShell volume resource type with provider/medium/location/subpath/
  access-mode/persistence attributes, `ResourceReference` storage dependencies,
  a passive storage-volume capability marker, a type-specific
  `storage.volume.provision` operation provider, typed wrapper, apply
  planning, and Resource Manager bridge coverage while keeping runtime
  availability out of normal attributes.
- The resource definitions reference providers now include a narrow service
  resource type with service kind/routing-mode attributes, `ResourceReference`
  target/network dependencies, a passive endpoint-source capability marker,
  reconcile operation, typed wrapper, apply planning, and Resource Manager
  bridge coverage while keeping port, endpoint, and target collections out of
  normal count attributes.
- The resource definitions reference providers now include a narrow virtual
  network resource type with virtual/default/readiness/provider attributes,
  passive virtual-network and ingress capability markers, a type-specific
  `reconcileEndpointMappings` operation provider, typed wrapper, apply
  planning, and Resource Manager bridge coverage while keeping endpoint and
  mapping observations out of normal attributes.
- The resource definitions reference providers now include a narrow Secrets
  Vault resource type with endpoint and secret-count attributes, an inspect
  operation provider, typed wrapper, and Resource Manager bridge coverage
  without storing secret values in Resource model state.
- Reference resource provider files are now grouped into provider-specific
  folders, with shared capability behavior in a dedicated capability folder,
  so provider-owned constants, validators, operations, projections, and
  registration stay inside clear management boundaries.
- The Resource model POC now tracks pending resource projection changes
  through `ResourceChangeSet`, supports explicit `ApplyChanges()`, and can
  render either full proposed or incremental `ResourceDefinition` change
  documents without implying graph-wide commit semantics.
- Applying `ResourceDefinition` changes to existing resource state now merges
  incremental interchange data into the current `ResourceState` while
  preserving persisted revision and timestamp metadata until graph commit.
- `Resource` projections can now turn incoming `ResourceDefinition` overlays
  into `ResourceChangeSet` instances so provider apply hooks and graph commits
  can validate and persist interchange-driven updates.
- Resource definition overlays now return a target-mismatch diagnostic instead
  of creating changes when the interchange definition points at another
  resource identity or type.
- The Resource model POC now routes staged `ResourceChangeSet` instances
  through provider-owned change apply providers, so a resource type can accept
  or reject proposed projection state before any future Resource Manager or
  persistence layer treats it as committed state.
- The Resource model POC now includes a graph-level definition change
  applier that stages incoming `ResourceDefinition` overlays against a graph
  snapshot, runs type-owned apply providers, and returns one commit-ready
  `ResourceGraphChangeSet`.
- The resource definition graph change applier now preflights incoming
  definition batches and rejects duplicate resource IDs or missing dependency
  targets before type-owned apply providers stage resource-local changes.
- The resource definition graph change applier now passes environment and
  principal context into resource resolution, allowing attribute validators to
  evaluate the same caller context used by type-owned apply providers.
- The Resource Manager bridge now exposes a definition apply service that
  applies incoming `ResourceDefinition` overlays through the graph model and
  returns staged changes plus the graph commit result for integration callers.
- Resource model integration tests now prove provider or Control
  Plane-owned apply policy can reject a `ResourceDefinition` overlay while a
  resource is running, or save the same proposed graph change while reporting
  that the resource type requires restart before the live resource
  materializes it.
- ASP.NET Core project graph apply now reports a restart-required diagnostic
  when runtime-shaping project attributes are changed while the project is
  running, keeping the saved graph configuration separate from live resource
  materialization.
- The Resource model POC now supports explicit create-missing behavior
  for deployment-definition apply flows, representing new resources as graph
  change sets and routing their initial state through type-owned apply
  providers before commit.
- The Resource model proposal now documents a store-backed graph
  projector option where Resource Manager-owned resource records can carry the
  Resource model graph payload and hydrate it through the same graph boundary.
- The Resource model POC now includes a generic graph store projector
  and in-memory projected state provider, proving that Resource Manager-owned
  records can preserve operational fields while JSON graph payloads are loaded
  and committed through the Resource model boundary.
- The Resource model POC now groups accepted resource changes into a
  versioned resource graph change set and proves persistence through an
  in-memory state provider that commits all accepted resource states under one
  graph version.
- The Resource model POC now includes an in-memory `ResourceGraphModel`
  for server-hosted graph state that stays synchronized with the state
  provider through explicit reload and commit boundaries.
- The Resource model POC now distinguishes graph version from persisted
  resource revision, with `ResourceRevision` mapped through the existing
  serialized resource `Version` field and advanced only for committed changed
  resources; committed resources also expose creation and last-modified
  timestamps through the resource projection and persistence record.
- The Resource model proposal now documents a hybrid event-history
  direction where graph commits can append durable events for audit,
  changelog, debugging, and future replay without making pure event sourcing
  the POC source of truth.
- The Resource model POC now returns a structured graph commit summary
  with commit status, changed resource counts, changed attribute and
  capability counts, and per-resource revision movement so consumers can act
  on committed, rejected, no-op, or stale changes.
- The Resource model POC now refreshes the stored resource graph version
  before a server-hosted graph model commits changes, keeping per-resource
  edits staged until the graph commit boundary can reject stale state or write
  through the state provider.
- The Resource model POC now exposes explicit graph refresh semantics on
  `ResourceGraphModel`, including full refreshes that advance the cached graph
  version and selected-resource refreshes that update resource data without
  making stale graph commits valid.
- The Resource model proposal now documents staged changes as
  unversioned transaction proposals, with graph versions and resource
  revisions assigned only when the resource graph commit boundary accepts
  changes.
- The Resource model POC now includes a small `ResourceGraphTransaction`
  facade that stages accepted resource changes against a graph snapshot and
  commits them once through `ResourceGraphModel`.
- The Resource model POC now supports an opt-in exclusive graph change
  boundary that holds the in-process `ResourceGraphModel` lock until the
  boundary commits or is disposed, while the proposal keeps the final
  transaction/change-context terminology open.
- The Resource model POC now separates graph change tracking, graph
  commit results, graph model transactions, graph state snapshots, and
  persistence providers into focused infrastructure files, and the proposal
  clarifies that Control Plane resource manager state remains a complementary
  operational model around the resource graph.
- The Resource model proposal now clarifies that the Resource model owns
  graph structure and resolvable behavior declarations, while Resource Manager
  owns the Control Plane operational model and composes API projections from
  both models when graph-aware behavior is needed.
- The Resource model proposal now documents the expected advantages of
  the new Resource model, including cleaner provider boundaries, lazy graph
  resolution, deliberate interchange formats, typed wrapper support, better
  persistence choices, and a safer Resource Manager replacement path.
- The Resource model POC now includes a separate Resource Manager bridge
  project that maps resolved Resource model resources to the existing
  `CloudShell.Abstractions.ResourceManager.Resource` projection and exposes
  them through `IResourceProvider`, proving the first integration seam without
  replacing Resource Manager storage or orchestration.
- The Control Plane tests now prove the Resource Manager bridge provider can
  participate in the existing `ResourceManagerStore` composition path, so
  registered Resource model resources flow through current registration
  filtering, metadata composition, capabilities, and actions.
- The Resource Manager bridge now includes a graph-backed provider that
  resolves `ResourceGraphSnapshot` state through `ResourceResolver` at the
  provider boundary before projecting resources into the existing Resource
  Manager shape.
- The Resource model POC now includes a graph resolver that resolves a
  target resource and its declared dependency closure from a
  `ResourceGraphSnapshot`, returning resolved resources and diagnostics for
  missing graph nodes or dependency cycles.
- The Resource model proposal now documents identity and authorization
  hooks as Resource model graph data, such as a `principal` field or a
  structured `attributes.principal` value that identity capabilities can
  interpret while operational realization stays in Resource Manager or the
  broader Control Plane.
- The Resource model POC now lets `ResourceClassDefinition` and
  `ResourceTypeDefinition` carry `ResourceAttributeDefinition` declarations
  for scalar default values and required-attribute rules, while keeping custom
  validation in provider or platform validator hooks.
- The Resource model POC now adds serializer-neutral value type and
  `ResourceAttributeValueShape` metadata so attribute definitions can describe
  primitive values and complex nested attribute definitions without making JSON
  the core definition contract.
- The Resource model POC now represents `ResourceClassDefinition` and
  `ResourceTypeDefinition` attributes as definition maps keyed by attribute
  ID, keeps `ResourceDefinition` attributes as value maps, and documents `:`
  as the stable ID namespace separator with `.` reserved for local hierarchy.
- The Resource model POC now validates class/type attribute default
  values against declared `ResourceAttributeValueShape` metadata, returning
  diagnostics for mismatched scalar kinds and missing required object fields.
- The Resource Manager bridge for the Resource model POC now exposes
  resolved Resource model diagnostics through the existing
  `GetResourceModelDiagnostics()` Control Plane store surface.
- The Resource Manager bridge for the Resource model POC now includes
  `IServiceCollection` registration helpers so hosts can register a graph
  backed Resource model provider through the existing `IResourceProvider`
  composition path.
- The Resource Manager bridge for the Resource model POC now includes a
  DI helper that builds `ResourceResolver` from registered class definitions,
  `IResourceTypeProvider` implementations, and attribute validators.
- The Resource model proposal now documents the expected provider
  migration path: port each resource type boundary completely, including
  definitions, validation, capabilities, operations, and provider behavior,
  before removing the older resource provider infrastructure.
- The resource definitions reference provider POC now registers the executable
  application resource type as a singular provider boundary, including type,
  capability, operation, projection, apply, and change handlers, without
  introducing a broad application-provider aggregate.
- The Resource Manager bridge for the Resource model POC now includes a
  generic graph-service DI helper that composes validation, projection, apply,
  operation, capability, and change services from separately registered
  resource-type providers.
- The Resource Manager bridge for the Resource model POC now includes an
  in-memory Resource graph registration helper so hosts can back the bridge
  with `ResourceGraphModel` instead of ad hoc snapshot delegates.
- The Resource model proposal now clarifies that capabilities and
  operations are integration points whose implementations may be owned by
  Resource Manager, orchestrators, provider packages, or other Control Plane
  services when those owners need to inject their own services and logic.
- The Resource model POC now includes a capability resolver so
  provider-owned capability behavior can be composed into type-specific
  resource projections without making the definition stop being the persisted
  data container.
- The Resource model POC now includes a validation pipeline that resolves
  definitions from registered resource type providers and then runs
  type-provider, capability-provider, and operation-provider validation with
  combined diagnostics.
- The Resource model POC now uses strongly typed class, type,
  attribute, capability, and operation IDs, adds an isolated resource type
  provider validation path, and introduces a separate
  `CloudShell.ControlPlane.Providers` project for the
  executable reference provider. The infrastructure project no longer
  references the broad `CloudShell.Abstractions` project just to borrow
  resource classes or attribute constants, keeping the experiment aligned with
  provider-boundary detangling.
- Added the experimental `CloudShell.ResourceModel` infrastructure
  project and `CloudShell.ResourceModel.Tests` POC test project for
  resource-definition envelopes, class/type inheritance, effective
  attribute/capability/operation resolution, diagnostics, and attached
  capability/operation provider dispatch. This follows
  [ADR-20260624-001](ADR.md#adr-20260624-001-prove-resource-definitions-in-an-isolated-experimental-project).
- Added a resource definitions, capability providers, and operation providers
  proposal to track the distinction between projected `Resource` instances and
  persisted `ResourceDefinition` intent, including DI-backed capability and
  operation providers as attached behavior over definition payloads and
  resource commands.
- The Resource model proposal now tracks inherited
  `ResourceClassDefinition` and `ResourceTypeDefinition` expectations,
  effective attribute/capability/operation resolution, and common plus
  provider-owned attribute validators.
- The Resource model proposal now clarifies that operations are declared
  resource behavior resolved like attributes and capabilities, with operation
  providers implementing matching resolved operations and optional source
  generators as a future facade/builder aid.
- The Resource model proposal now distinguishes capabilities from
  operations and sketches resource type provider change planning for
  definition updates using resolved diffs and runtime state.
- SQL Server declared database child-resource projection now lives in
  `SqlServerDatabaseResourceProjector`, moving another resource-type concern
  out of `ApplicationResourceService`.
- Application infrastructure projection profile selection now lives in
  `ApplicationResourceProjectionProfiles`, making top-level projection
  decisions reusable outside `ApplicationResourceService`.
- Application local port allocation now lives in `ApplicationResourcePortResolver`
  with a shared stable hash helper, reducing endpoint/projection coupling in
  `ApplicationResourceService`.
- Removed the unused SQL database normalization partial from
  `ApplicationResourceService` after SQL database projection moved to a
  SQL-specific projector.
- Application provider UI pages now depend on focused operation contracts
  instead of injecting `ApplicationResourceService` directly.
- Container app deployment and revision history reads now live in
  `ApplicationContainerHistoryService` behind
  `IContainerApplicationHistoryOperations`.
- SQL Server database inspection now lives in
  `SqlServerDatabaseInspectionService` and shares SQL connection creation with
  provider reconciliation code.
- The SQL Server credential API now depends on
  `ISqlServerCredentialResolutionOperations` instead of the full application
  resource service.
- SQL Server managed credential naming now lives in a focused helper shared by
  credential resolution, grant status, and reconciliation.
- SQL Server credential resolution now lives in
  `SqlServerCredentialResolutionService` behind the existing focused
  operation contract.
- SQL Server permission grant status inspection now lives in
  `SqlServerGrantStatusService` behind the SQL Server provider operation
  contract.
- SQL Server database and access reconciliation now lives in
  `SqlServerDatabaseReconciliationService`, leaving the application service to
  trigger reconciliation from lifecycle actions.
- Application resource definition lookup now has a focused
  `ApplicationResourceDefinitionSource` for resource-type providers.
- Application running-state checks now have a focused
  `IApplicationResourceRunningStateOperations` contract used by SQL services.
- Application configuration pages now use a focused
  `IApplicationResourceConfigurationOperations` contract for definition edits
  instead of the broader application management operations.
- Application registration pages now use a focused
  `IApplicationResourceRegistrationOperations` contract for definition setup
  instead of the broader application management operations.
- Remaining application provider UI pages now depend on focused definition,
  running-state, and configuration contracts instead of broad application
  management operations.
- Removed the unused broad `IApplicationResourceManagementOperations`
  provider contract after UI and provider services moved to focused
  application operation contracts.
- Application registration operations now use a dedicated focused adapter over
  definition lookup and definition registration instead of the shared
  application resource service.
- Application configuration operations now use a dedicated focused adapter over
  definition lookup, running-state checks, and definition registration instead
  of the shared application resource service.
- `ApplicationResourceService` no longer advertises itself as the application
  definition-source contract; `ApplicationResourceDefinitionSource` owns that
  provider-facing boundary.
- Application declaration application now uses a dedicated focused adapter over
  declared provider options and registration operations instead of the shared
  application resource service.
- Application resource template import/export now uses a dedicated focused
  operation service instead of the shared application resource service.
- Host-scoped application process cleanup now uses a dedicated cleanup
  provider instead of the shared application resource service.
- SQL Server reconcile-access action IDs now live outside the shared
  application resource service so projectors do not reference the service for
  constants.
- Application app-setting and environment-variable configuration providers now
  use a dedicated settings provider instead of the shared application resource
  service.
- Application process and container monitoring now use a dedicated monitoring
  provider instead of the shared application resource service.
- Application orchestration descriptor operations now use a dedicated
  descriptor provider backed by `ApplicationWorkloadConfigurationProvider`
  instead of the shared application resource service.
- Container runtime process tracking now lives in
  `ApplicationContainerProcessTracker`, and application running-state checks
  use a focused operation instead of the shared application resource service.
- Application resource graph projection and runtime container child-resource
  projection now live in `ApplicationResourceProjectionSource` instead of the
  shared application resource service.
- The remaining application runtime/procedure coordinator is now
  `ApplicationResourceRuntimeOperations`; the old `ApplicationResourceService`
  type is no longer required by provider-facing application infrastructure.
- Application configuration-entry and secret setting resolution now lives in
  `ApplicationResourceSettingResolver` instead of the runtime/procedure
  coordinator.
- Application resource action availability and start/restart preflight checks
  now live in `ApplicationResourceActionAvailabilityOperations` instead of the
  runtime/procedure coordinator.
- Application workload and runtime environment-variable composition now lives
  in `ApplicationResourceEnvironmentVariableResolver`, shared by workload
  descriptors and process/container startup.
- Application volume mount materialization and validation helpers now live in
  `ApplicationResourceVolumeMounts` instead of the runtime/procedure
  coordinator.
- Container app image and replica update operations now live in
  `ContainerApplicationUpdateOperations` behind
  `IContainerApplicationUpdateOperations`; the runtime/procedure coordinator
  keeps lifecycle execution and container-app orchestration hooks.
- Container app deployment description now lives in
  `ContainerApplicationDeploymentDescriptionOperations`, separating
  Resource Manager deployment shape projection from runtime service execution.
- Container app orchestrator deployment planning is now a provider-owned
  service consumed by deployment description operations, so the internal
  deployment-controller boundary can be extended without static helpers.
- Orchestrator deployment apply now normalizes the deployment definition once
  and stores it on the applied deployment before materialization, keeping the
  revision record aligned with the desired runtime state used for replica
  group reconciliation.
- Container app post-apply cleanup now skips the legacy stable-replica
  teardown bridge when deployment apply already had previous replica-group
  state, so scale-only reconciliations do not tear down orchestrator-managed
  replicas or ingress after the replica-group controller has handled the diff.
- Container app orchestrator service description now lives in
  `ContainerApplicationOrchestratorServiceDescriptionOperations`, separating
  Resource Manager service capability and service shape creation from runtime
  service instance execution.
- Container-backed application service preparation now lives in
  `ApplicationContainerOrchestratorServicePreparationOperations`, separating
  registry login, container network preparation, and replicated-app ingress
  stop preparation from runtime service instance execution.
- Container image materialization now lives in
  `ApplicationContainerImageMaterializer`, separating project container
  publish, Dockerfile build, and shared replica build caching from runtime
  procedure coordination.
- Container app deployment outcome handling now lives in
  `ContainerApplicationDeploymentOutcomeOperations`, separating post-apply,
  failed-apply, and tear-down planning from runtime service execution.

### 2026-06-23

#### Changed

- Default orchestrator deployment apply now materializes service instances with
  revision-scoped runtime names so container app image deployments can start new
  replica containers beside the currently serving revision before routing
  cutover.
- Orchestrator services now derive an explicit revision-scoped replica group
  for materialized resource instances, and container app runtime replica
  resources expose the group id alongside deployment, service, and revision
  metadata.
- Orchestrator revisions and internal deployment history now retain the
  materialized replica group snapshot produced by deployment apply, making the
  applied replica set inspectable across revision records.
- Default orchestrator and container app runtime paths now use replica groups
  as the primary replication abstraction inside an orchestrator-managed service
  shape, while still allowing providers to manipulate individual materialized
  resource instances where required.
- Replica groups now expose a change model for active revision scaling, and
  Resource Manager deployment apply uses it to add or remove group members
  instead of making container app providers manually diff replica counts.
- Default deployment apply now reconciles capacity changes for the active
  versioned replica group through Resource Manager deployment history, so scale
  changes produce Environment revisions while preserving unchanged group
  members.
- Resource Manager lifecycle start now applies provider-described deployments
  for deployment-capable resources, giving container apps an initial
  deployment/environment-revision baseline instead of treating first start as
  an unversioned provider side effect.
- Container app replica scaling no longer starts or removes replica containers
  inside the shared application service. The provider updates app intent and
  Resource Manager deployment apply reconciles the replica group.
- Resource procedure results now distinguish runtime reconciliation from
  restart-required prompts, so container app image and replica updates can
  request deployment apply without telling the UI that the whole resource must
  restart.
- Container app revision numbering and revision-history behavior now lives in
  a dedicated revision service with direct unit tests, starting the application
  service split by moving revision tracking away from runtime process/container
  helper code.
- Application workload configuration mapping now lives in a dedicated factory
  with direct unit tests for workload kind selection, common runtime
  attributes, and replica-mode behavior, reducing the mapping responsibility
  inside `ApplicationResourceService`.
- Log selection links now use the `logSourceId` query parameter in the global
  and resource-scoped log views, aligning the UI route contract with the
  source-first logging model.
- Application container-host resolution now lives in
  `ApplicationContainerHostResolver`, giving application provider units a
  focused boundary for host selection and capability validation.
- Application log-source discovery and reads now live in `ApplicationLogProvider`
  instead of `ApplicationResourceService`, continuing the split between shared
  application infrastructure and provider-owned concerns.
- Container app orchestrator deployment shape now lives in a dedicated factory
  with direct unit tests for service identity, deployment inputs, revision
  scoping, and status mapping, while deployment-history decisions remain in
  `ApplicationResourceService`.
- Application runtime state projection and transient lifecycle tracking now
  live in a dedicated tracker with direct unit tests for fresh/expired
  starting/stopping state, running fallback, and clear-starting/clear-stopping
  behavior.
- Application resource attributes and capabilities are now projected through a
  dedicated projection factory with direct tests for replica deployment
  attributes, volume materialization status, and capability flags.
- ASP.NET Core Web project runtime environment and dotnet run/watch argument
  policy now live in ASP.NET Core project provider-owned units with direct
  tests, while shared application infrastructure delegates to them.
- ASP.NET Core Web project endpoint defaulting and launch-settings endpoint
  discovery now live in ASP.NET Core project provider-owned units with direct
  tests.
- ASP.NET Core Web project definition normalization now lives in an ASP.NET
  Core project provider-owned rule, separating legacy dotnet argument parsing
  and hot-reload policy from generic project-backed application cleanup.
- Container app revision and replica normalization now lives in a
  container-app-owned rule, while the shared application normalizer fallback
  only constructs provider-neutral project/container-backed cleanup rules.
- Container app image-deployment planning now lives in a container-app-owned
  planner with direct tests for produced app revisions, deployment history, and
  image-only replica-mode preservation.
- Container app replica-scaling planning now lives in a container-app-owned
  planner with direct tests for requested replica intent and validation.
- Container app deployment failure planning now lives in a container-app-owned
  planner with direct tests for base-revision lookup and rollback state.
- Container app deployment tear-down planning now lives in a container-app-owned
  planner with direct tests for superseded revision and legacy stable replica
  group cleanup decisions.
- Container app runtime revision scoping now lives in a container-app-owned
  policy with direct tests for environment revision and active app revision
  history.
- Container app deployment-applied planning now lives in a container-app-owned
  planner with direct tests for recording materialized environment revisions.
- Container app deployment store, revision service, and orchestrator deployment
  factory files now live under the `ContainerApp` provider directory.
- Top-level application resource projection now lives in a reusable projector
  helper with direct tests for endpoint mapping, SQL actions, and replicated
  container app health-check projection.
- The refactoring tracker now clarifies that resource providers are an umbrella
  for separate resource-type concerns such as projection/listing, lifecycle,
  logs, monitoring, and change application, while shared application
  infrastructure remains a toolkit rather than an inventory owner.
- Resource model documentation now separates declared resources from
  provider/runtime projections, calling out that `GetResources()` currently
  returns a unified graph that can include artifacts which were not explicitly
  declared.
- Resource model documentation now clarifies that declared and
  projected/listed resources can both be referenced, while projected resources
  remain read-only unless the owning provider exposes operations or change
  handling for them.
- Resource model documentation now describes resource definitions as identity,
  type, typed payload, and provider-owned attributes, with serialized formats
  such as JSON treated as projections of that structure.
- Resource Manager projections now include `resource.graph.membership`
  metadata so consumers can distinguish declared/registered resources from
  provider-projected artifacts without splitting the resource graph.
- Application resource stable identifier and runtime container resource ID
  generation now lives in a tested helper shared by projection, logs,
  observability, and runtime child-resource concerns.
- `ILogProvider`, `ILogStore`, `ILogManager`, the Control Plane API, and the
  remote client now use `LogSource` as the log discovery contract; legacy
  `LogDescriptor` discovery support and `/logs` descriptor endpoints have been
  removed.
- `ILogProvider` runtime access methods are now source-addressed as
  `ReadLogSourceAsync` and `StreamLogSourceAsync`, aligning provider access
  with `LogSource` discovery.
- Application resource log discovery now returns `LogSource` records directly
  instead of manufacturing `LogDescriptor` compatibility metadata for
  application and runtime-container sources.
- Resource activity log discovery now stays source-first and no longer
  projects activity sources back into descriptor-shaped compatibility metadata.
- Configuration Store and Secrets Vault service log discovery now returns
  `LogSource` records directly instead of descriptor-shaped compatibility
  metadata.
- Docker host diagnostics and container log discovery now returns `LogSource`
  records directly instead of descriptor-shaped compatibility metadata.
- The Control Plane log-source catalog now aggregates resource declarations
  and contributed `LogSource` records directly.
- The deployment proposal now clarifies that deployment definitions describe
  resource intent through resource definitions and provider-owned attributes,
  with serialized formats treated as projections of that model.
- Application resource documentation now includes a provider layering diagram
  that separates raw Resource Provider infrastructure, the Application Resource
  Provider toolkit, and the built-in dogfooded application resource providers.
- Development workflow docs now call out local Docker daemon crash handling for
  Docker-backed sample verification, including using `docker info` to
  distinguish host/runtime failures from product regressions.
- Environment and container app scaling views now show deployment-record
  replica-group details, making scale reconciliation visible through runtime
  revision, replica group, requested replica slots, and materialized replicas.
- Container app projection now preserves revision-scoped replica group and
  runtime container names after deployment state is persisted without
  provider-owned deployment history, keeping health and log sources aligned
  with the containers the orchestrator materialized.
- Liveness lifecycle projection now degrades a parent resource when only some
  runtime scopes fail to respond, instead of marking the whole replicated
  resource stopped while healthy runtime scopes are still serving.
- Replica scale deployments now run post-apply cleanup, and container apps can
  retire legacy stable replica groups after a revision-scoped group is
  materialized even when provider-owned deployment history is missing.
- Default deployment apply now returns replica groups retired by a replacement
  runtime revision, so post-apply cleanup follows from the deployment outcome
  instead of provider-specific predecessor inference.
- Container app replica-group tear-down now removes retired local Docker
  containers instead of only stopping them, preventing stale retired replicas
  from remaining visible as resources and log sources.
- Deployment and container app proposals now define replica groups in terms of
  requested replica slots, with slot-focused restart/replacement policy owned
  by a Resource Manager orchestration reconciler instead of provider-specific
  loops.
- Replica groups now expose requested replica slots and occupied slot count in
  the domain model, allowing future reconciliation to distinguish vacant slots
  from an intentionally reduced replica group.
- Container app declarations can now configure replica-group management policy,
  and deployment metadata distinguishes requested replica slots, materialized
  slots, and occupied replica count.
- Resource Manager orchestration now performs an initial liveness-driven
  replica slot replacement for unhealthy container app slots, emitting
  replica-management events for the slot decision and replacement outcome.
- Resource health refresh now queues unhealthy replica slot observations for a
  replica-group reconciliation service instead of running replacement work
  inline with health evaluation.
- Replica slot reconciliation now processes unhealthy slot observations while
  a container app remains degraded, so an app that was already degraded can
  still replace a killed replica after a later health refresh.
- Replica slot reconciliation now targets the latest active materialized
  replica group from deployment history when one exists, instead of deriving
  the repair target from provider default service declarations.
- Replica slot replacement now restarts the failed slot occupant without
  rerunning full service preparation, avoiding project container rebuilds during
  local replica repair.
- The container app Scale and replicas view now displays requested replica
  slots as the primary rows, with optional occupant details and auto-refresh so
  slot repair transitions are visible.
- The container app Scale and replicas view now prefers parent runtime-scope
  health observations when rendering slot health, so a failed replica slot is
  visible even when the last projected runtime occupant still exists.
- Replica slot reconciliation now retains queryable slot runtime state for
  unhealthy, repairing, repaired, and repair-failed slots, including attempt
  counts and provider results, so future UI/API surfaces do not need to infer
  repair status from health events or container listings.
- Resource Manager now exposes replica slot reconciliation state through the
  Control Plane manager/API/client surface, and the Environment page shows
  slot repair status alongside deployment history and materialized runtime
  state.
- The Environment page now shows active replica groups from deployment records
  rather than only counting projected resource attributes, correlating each
  group with requested slots, occupied slots, materialized replicas, and slot
  reconciliation status.
- Replica slot reconciliation state now records the targeted service, replica
  group, and runtime revision when repair is processed, and Environment
  replica-group diagnostics only correlate slot states for the same materialized
  group so scale changes are not presented as repairs.
- Environment revisions on the Environment page now prefer deployment-record
  history over projected resource attributes, showing revision number,
  based-on revision, provisioned-by, and created time when the deployment
  record provides them.
- The repository now includes `ControlPlane.http` as a quick manual endpoint
  scratchpad while the Control Plane OpenAPI document remains the served API
  specification.
- Architecture and orchestrator deployment documentation now include diagrams
  that show Resource Manager as the facade over deployment, orchestration,
  environment revisions, replica groups, and runtime providers.
- The Resource Manager resource table now refreshes its projected resource
  model immediately after lifecycle actions complete, keeping row state aligned
  with the resource detail view after starts and stops.
- Resource Manager orchestration now has an internal service tear-down boundary
  so orchestrator services can stop their materialized runtime resources
  separately from incremental deployment setup.
- Resource Manager orchestration now tears down superseded container app
  replica groups as a separate post-apply operation instead of hiding cleanup
  inside deployment apply.
- Default orchestrator deployment apply now logs rollback events and attempts
  best-effort teardown of the candidate replica group when setup fails before a
  revision is produced.
- Container app deployment apply failures now notify the provider so failed
  candidate app deployments/revisions are marked failed and the previously
  active app revision remains active.
- Local Docker container app deployment now preserves local/Docker Hub image
  tags, passes the inspected image platform when starting containers, scopes
  automatic replica probe ports by revision, and uses short network aliases for
  revision-scoped ingress targets.
- Container app container startup now waits for declared HTTP
  startup/readiness checks, or HTTP health checks when no explicit
  startup/readiness check is present, before reporting a replica as
  materialized for deployment revision activation.
- Container app deployments now surface recent orchestrator deployment,
  readiness, rollback, and cleanup activity on the Deployment tab, while
  post-apply cleanup of superseded replica groups is best-effort and reported
  as warning activity instead of failing an already-applied revision.
- Container app Resource Manager UI now separates the deployment operation
  from revision inspection: the Deployment tab focuses on deploying an image
  and reading deployment events, while the new Revisions tab shows current and
  previous app configuration revisions.
- The deployment/revision and container app proposals now define the internal
  MVP as a generalized Resource Manager orchestration deployment model, with
  container apps as the first validation path while leaving public deployment
  APIs, restore, retention, traffic strategies, and adapter mappings flexible.
- Deployment/revision documentation now defines restore as a new deployment
  based on the materialized state captured by a selected revision, with the
  resulting revision recording the based-on revision relationship instead of
  reactivating the old revision object, while still allowing additional
  deployment input before the new revision is materialized. Ordinary
  deployments default the based-on revision to the current active or latest
  successful revision.
- Deployment/revision documentation now describes future state merge from
  revisions as a deployment-authoring workflow that composes selected
  materialized-state snapshots, using deployment records for diff context, into
  a final deployable state.
- Deployment/revision documentation now defines the orchestrator-level
  implementation boundary for `BasedOnRevisionId`: orchestrators track the
  metadata and materialized revision state, while Resource Manager or
  provider-owned workflows author restore and merge deployments.
- Orchestrator deployments and revision outcomes now carry `BasedOnRevisionId`.
  Resource Manager deployment apply defaults it to the active/latest
  successful revision for the same resource service and preserves explicit
  based-on revision ids for restore-like deployments. Revision outcomes also
  carry `ProvisionedBy` so the materialized snapshot records who provisioned
  the deployment that produced it.
- Orchestrator revision `Id` is documented as the CloudShell-wide unique
  identifier, while `RevisionNumber` is now treated as the service-scoped
  chronological ordinal for revision history.
- Container app revision records now carry app-local revision numbers and the
  provisioned-by actor, and the Revisions tab uses the revision number as the
  visible identifier while retaining the unique revision id in metadata.
- The deployment/revision proposal has been split by ownership: container app
  revisions are documented as app-owned configuration-management snapshots,
  while orchestrator revisions are documented as environment-history records
  produced by applying desired runtime state. The orchestrator deployment is
  the primary operational object; the environment revision is historical
  traceability.
- Orchestrator environment revision ids are now represented by
  `ResourceOrchestratorEnvironmentRevisionId` and generated separately from
  deployment/runtime revision ids, so container app revision ids are not reused
  as Resource Manager environment revision identities.
- Orchestrator deployment specs now expose a deployment-definition structure
  with typed service definitions, grouped resource definitions, and standalone
  resource definitions, separating the domain structure from any eventual JSON,
  builder, database, or API projection format.
- Orchestrator environment revisions now retain the deployment-definition
  snapshot that produced the successful environment change, so revision history
  can track the service/resource structure independently of deployment format.
- Resource Manager now has an Environment page in the main menu for inspecting
  the current host environment's deployments, environment revisions, replica
  groups, materialized resources, and recent deployment events without moving
  orchestrator concepts into the container app-specific UI.
- Container app deployment apply success now records the produced orchestrator
  environment revision id on the app definition and projects it onto the stable
  app resource and hidden runtime replica resources for environment-level
  diagnostics.
- The Environment page now shows a `baseline-current` revision for the current
  declared resource graph alongside deployment-produced environment revisions,
  so a freshly started host still has an inspectable logical environment
  revision.
- Environment inspection now gives revision and materialized deployment tables
  the full page width and labels the event feed as environment activity, so
  scale-only replica updates are not presented as deployment operations.
- Resource Manager now exposes read-only deployment records through the
  Control Plane API/client and Environment page, showing deployment attempts,
  status, produced environment revision, based-on environment revision,
  provisioned-by actor, and replica-group outcome without adding public
  deployment execution commands.
- The deployment proposal and Environment page now describe the current rows as
  host-scoped environment revisions, while deferring a fuller
  Control Plane Environment model and its tenancy, authorization, isolation,
  retention, and placement semantics.
- Resource Manager deployment coordination now lives separately from
  orchestration execution under dedicated Deployment and Orchestration
  namespaces, with the default deployment service reusable for orchestrators
  that do not expose a native deployment concept.
- Resource Manager implementation files are now organized by concern across
  Health, Recovery, Identity, Networking, Observability, Templates, Platform,
  Deployment, and Orchestration namespaces while keeping common programmatic
  declaration extensions on the general Resource Manager authoring surface.
- Deployment replica projection now distinguishes requested replica slots
  (`deployment.replicas.requestedSlots`), materialized slots
  (`deployment.replicas.slots`), and occupied replica count
  (`deployment.replicas.count`).
- FileSystem volumes can now be attached to executable and ASP.NET Core
  project resources through the same `ResourceVolumeMount` model used by
  container apps, with Resource Manager Storage tabs and local process
  filesystem-link materialization that keeps durable state owned by the volume
  resource.

### 2026-06-22

#### Changed

- Resource health checks now carry a shared probe source abstraction, with HTTP
  as the built-in source and a provider-facing probe evaluator interface for
  non-HTTP resource health signals.
- Resource recovery now has an initial Control Plane policy and status surface
  for resource-scoped automatic restart configuration, with restart execution
  deferred to a later recovery controller slice.
- Resource recovery refresh now evaluates liveness health signals, tracks
  failure thresholds and backoff state, and invokes the normal Restart
  lifecycle action when recovery is due.
- Resource recovery now has an opt-in local polling host that enumerates
  enabled recovery policies and calls the shared recovery refresh path without
  making request-serving Control Plane hosts the long-term polling owner.
- Resources now project separate liveness and recovery capabilities, with
  recovery derived only when a resource has a liveness signal and lifecycle
  action support that can restore it.
- Unhealthy liveness now projects active resources as `Degraded`, keeping
  liveness visible in the resource lifecycle status that recovery policy can
  react to.
- Liveness check results now carry structured outcomes so
  responding-but-unhealthy signals can keep active resources `Degraded`, while
  no-response liveness signals can project active resources as `Stopped`.
- Liveness-driven lifecycle projection now waits for the configured failure
  threshold, records degraded or unexpectedly stopped resource activity when
  the threshold is reached, and passes recovery causes into restart lifecycle
  events. Liveness and recovery now wait for resources to be running, so
  intentionally stopped resources are not probed for liveness or automatically
  restarted.
- Docker host resources now project provider-owned liveness for Docker API
  reachability. Unavailable Docker hosts are observed as `Degraded` rather than
  recovered by CloudShell, and degraded resources continue liveness probing so
  restarting Docker can return the host to `Running`.
- The Application Topology sample now enables recovery for its API web project
  through a resource-builder recovery declaration so liveness and recovery can
  be validated against a real application resource.
- Resource Manager generated details now include a Management > Recovery tab
  for resources with recovery support, showing recovery policy and runtime
  status, with the resource Health tab linking to Recovery.
- Resource health checks now support per-check polling interval overrides and
  per-check result timestamps, and SQL Server resources declare a
  provider-native liveness check through their TDS endpoint.
- Resource health check results can now include scoped observations so
  provider-owned aggregate checks can report per-replica, dependency, route,
  or runtime-scope details without adding scope metadata to resource health
  declarations.
- Replicated container app HTTP health checks now project onto the hidden
  runtime replica resources, keeping the declaration on the container app
  definition while preparing the Control Plane to poll replica health directly
  when providers can expose replica probe addresses.
- Runtime replica health observations now roll up into an aggregate health
  assessment on the stable container app resource, and a Replicated Container
  Health sample verifies the parent assessment and scoped replica observations.
- Container app Logs, Traces, Metrics, and Monitoring views now stay anchored
  on the stable container app resource while projecting contained runtime
  replica log sources, telemetry scopes, and replica-tagged resource metrics
  for overview and drill-down.
- Container app deployments now track app-owned revision history entries with
  image, requested replicas, based-on revision, timestamp, and trigger
  metadata, and the Deployment tab surfaces that history.
- Container app image deployments now also record provider-owned app
  deployment history outside the desired application definition, correlating
  each deployment request to the produced app revision and orchestrator
  deployment metadata for the Deployment tab.
- Container app revision history now has a provider-owned operational
  projection alongside app deployment history, allowing the Deployment tab to
  show active and superseded app revisions without treating revision history
  as desired application configuration.
- The Control Plane now has an internal orchestrator deployment-apply boundary
  so deployment specs can be dispatched to the selected orchestrator without
  resource domains directly manipulating runtime replicas, ingress, or cleanup.
- Running container app image deployments now ask the provider for the current
  orchestrator deployment spec and apply it through the selected orchestrator
  instead of surfacing a restart-required result when runtime reconciliation is
  available.
- Container app orchestrator deployment description is now advertised only by
  the container app provider boundary, keeping the shared application
  infrastructure from registering provider-facing deployment facets directly.
- Default orchestrator deployment apply now records service reconciliation and
  replica materialization activity events, giving container app deployments
  rollout milestones that can support future live deployment visualization.
- Orchestrator deployment apply now produces an orchestrator revision result
  and records internal Control Plane deployment history for apply attempts,
  successful revisions, and failures without exposing orchestrator deployments
  as a public management API.
- Default orchestrator deployment apply now records routing update milestones
  for endpoint-bearing services after replica materialization, clarifying the
  handoff from an uploaded image deployment to remapping service traffic onto
  the new replica revision.
- SQL Server database declarations now use `DeclareDatabase(...)`, and local
  development or test resources can opt in to missing database creation with
  `DeclareDatabase(...).EnsureCreated()` instead of creating declared
  databases by default.
- The shared application-resource projection seam is now public: custom
  application-like providers can subclass `ApplicationResourceTypeProvider`
  and provide an `ApplicationResourceProjection` while reusing the common
  application declaration, template, lifecycle, descriptor, and action
  availability path.
- Built-in application resource providers now consume split provider-facing
  contracts for definitions, procedures, templates, declarations, descriptors,
  action availability, container-app behavior, and SQL Server permission status
  instead of taking a direct dependency on the full application provider
  facade.
- Custom application-like providers can now declare an
  `ApplicationResourceDefinition` with their own provider ID through the shared
  application resource declaration helper, reusing the common builder defaults
  for environment variables, endpoints, probes, recovery, log formats, storage,
  and other application settings.
- Application registration and update UI now builds application definitions
  through `ApplicationResourceDefinitionBuilder` instead of directly invoking
  the definition constructor, reducing UI coupling to the full definition
  shape.
- Application setup/update now materializes provider-owned application
  definitions through `ApplicationResourceDefinitionRegistrationService`, with
  definition normalization isolated in `ApplicationResourceDefinitionNormalizer`
  while Resource Manager registration, grouping, and dependency synchronization
  remain on the same path used by other resources.
- Application definition normalization now supports provider/type-specific
  `IApplicationResourceDefinitionNormalizationRule` implementations, with the
  built-in project, ASP.NET Core endpoint, container-backed, and SQL Server
  defaults moved out of the shared normalizer.
- Application resource docs now frame the provider direction as a composable
  toolkit for custom resources backed by local executables, ad-hoc containers,
  or Resource Manager-managed sub-resources with default lifecycle,
  observability, endpoint, health, configuration, storage, and cleanup wiring.
- The Replicated Container Health sample now configures replica-aware logs,
  trace spans, and request metrics so the container app's Logs, Traces,
  Metrics, and Monitoring views can be verified against a realistic demo API.
- Runtime replica log sources now resolve before generic application log
  sources and parse JSON console records into structured log entries, so
  replica Logs views can show app-emitted structured fields.
- Application log sources now default stdout/stderr streams to plain text and
  expose programmatic source-format remapping; replicated container apps
  project the parent source format to runtime replica log sources and only
  parse replica JSON console output when that format is declared.
- Application runtime log parsing and resource log source projection are now
  factored out of `ApplicationResourceService`, starting the shared
  application infrastructure cleanup without changing provider behavior.
- `ApplicationResourceService` is now documented as the built-in application
  provider facade rather than the desired final abstraction; future shared
  application infrastructure should split role-specific provider-facing
  services only where extension authors need stable reuse.
- Container-host command execution and capture are now factored out of
  `ApplicationResourceService`, keeping Docker/Podman process invocation,
  environment setup, command logging, and output capture behind a smaller
  application infrastructure helper.
- Local process definition construction for application resources is now
  factored out of `ApplicationResourceService`, and obsolete process
  start-info helpers left behind by the `LocalProcessRunner` split were
  removed as the shared provider primitives continue moving away from
  provider-specific service concerns.
- SQL Server startup no longer creates missing declared databases. Declared
  databases are projected expected child resources; database creation remains
  an application or migration responsibility until an explicit SQL
  management action is added.
- Container app deployment attributes now include
  `deployment.replicas.materialized` for app-owned runtime replica resources,
  while the previous `deployment.replicas.projected` attribute remains
  populated as a compatibility alias.
- Runtime replica materialization diagnostics now use
  `orchestratorMaterialized` for app-owned replicas, while the provider-created
  resources proposal records future projected-resource facade resolution as a
  separate concept.
- Resource-scoped Logs views now keep navigation anchored on the selected
  parent resource when choosing projected runtime replica log sources.
- The global Health page now includes visible resources with aggregate health
  assessments even when the concrete probe declarations live on projected
  runtime resources, while default summary counts stay focused on visible
  resources instead of hidden runtime projections.
- The global Health page now groups contained runtime resources under their
  parent resource with an expand affordance, keeping container apps as the
  primary row while still allowing replica health inspection.
- Container app Scale and replicas now shows each projected replica's health
  assessment, most relevant check detail, contributing check counts, and last
  observation time so runtime observations are visible next to replica state
  and placement.
- Container app replica count changes now run through a dedicated Scale and
  replicas command, and running replicated apps can scale between replica
  counts without forcing a full resource restart.
- Resource Health now links aggregate runtime-scope observations to the
  resource-owned Scale and replicas view when the resource type exposes one.
- The global Health page now links resources directly to their resource-scoped
  Health tab instead of sending users back to the resource overview.
- Replicated container app runtime replicas now materialize probe-only
  endpoint mappings for active local Docker replica health checks, allowing
  HTTP health and liveness probes to be evaluated per replica while the stable
  app endpoint remains the normal traffic ingress.
- ASP.NET Core project-to-container declarations can now pass an explicit
  `AsContainer(tag: "...")` image tag, and the Replicated Container Health
  sample uses an explicit local image tag for its test web app image.
- Container application starts now materialize project-backed images before
  preparing the runtime service, and container app stops remove the replicated
  ingress container from the service-provider path.
- Runtime-discovered Docker containers now map Docker `created` and terminal
  states to `Stopped`, `restarting` to `Starting`, and `removing` to
  `Stopping`, avoiding misleading startup status for projected containers.
- Health status pills now have a shared `HealthPill` component used by the
  resource Health views, dashboard issue list, resource inventory, and
  container app replica table.
- Resource health check declarations now deserialize reliably after persistence
  when they use either the HTTP compatibility fields or a provider-owned probe
  source.
- Documented the health vocabulary split: liveness is an observation, while
  health is an assessment that may include liveness, readiness, dependencies,
  provider-owned status, and aggregate application data.
- Recovery remains available for stopped resources that can be started, and an
  enabled recovery policy can start a stopped resource after it previously
  observed a healthy signal.
- Added a service observability and degradation proposal for service-first,
  replica-aware local-development telemetry correlation, common views, load
  and capacity context, established telemetry interfaces, extension
  abstractions, and redacted public reports.
- The service observability proposal is now framed as service telemetry and
  degradation: Telemetry is the product/API surface for emitted logs, traces,
  metrics, scopes, and events, while observability remains the broader
  capability that also includes health, liveness, recovery, monitoring, and
  correlations.
- Application Topology request-count metric panels now show a cumulative
  `http.server.requests.total` counter instead of summing the most recent 100
  per-request samples.
- SQL Server overview connection strings now omit the SA password while
  keeping the password available only through the masked password field.
- Resource Manager resource relationship cards, resource-reference pills, and
  application overview resource cards now show resource-type icons for faster
  scanning.
- Dashboard, Health, and Observability summary cards now use a shared metric
  card with prominent area icons, while generated information cards use the
  same left badge treatment as resource cards for consistency.
- SQL Server database rows, container replica tables, and the common Health
  table now use a shared resource table identity component for consistent
  icon, title, and secondary-label rendering.
- Docker container host views now use the shared resource table and identity
  components for the projected container list.
- Resource Manager and observability pages now use the shared empty-state
  component instead of locally hand-coded empty-state markup for simple empty
  and not-found states.
- Users, Extensions, Settings, Health, Resource Templates, custom shell views,
  Resource Manager settings, and tabbed resource panels now use the shared
  shell panel header component instead of repeated local header markup.
- Log, trace, and metric explorers now share a telemetry explorer header
  component for source summaries and toolbar controls.
- Resource-scoped activity, telemetry, monitoring, health, and service graph
  views now share a small resource activity header component instead of
  repeating the same inline title and action layout.
- Shell, observability, and Resource Manager pages now use a shared compact
  page heading component for standard eyebrow, title, description, and action
  layouts.
- Composition-backed shell summaries now use a shared summary tile component
  with component-scoped styling instead of repeated selected-type card markup.
- Dashboard, Health, and Observability navigation rows now use shared activity
  list and link components with row-state styling contained in component CSS.
- Dashboard, Health, and Observability panels now use a shared shell panel
  component with component-scoped card styling.
- Local user and resource-type lists now use shared shell entity row and tag
  list components instead of global provider-row and tag-row markup.
- Resource Manager, Docker provider, application provider, configuration
  provider, and shared primary-action forms now use shared `FormPanel` and
  `FormActions` components instead of repeated form wrappers and global form
  layout CSS.
- Summary metric cards now support compact rendering, and summary metric cards
  and grids own their styling through component-scoped CSS instead of
  page-level hand-coded markup.
- Dashboard, Health, and Observability summary rows now use the shared summary
  metric grid component instead of the old global `metric-grid` styling.
- Resource health, SQL Server database, and container replica tables now use a
  shared resource table component with scoped styling instead of hand-coded
  table wrappers and global table CSS.
- Documented CloudShell UI component organization guidance for view-local,
  feature-local, Resource Manager-shared, and product-shared components.
- Resource table identity and health history chart styles now live with their
  components through scoped CSS instead of the global app stylesheet.
- Added a Resource Manager project-structure proposal for separating shell
  hosting, Resource Manager shared concepts, Resource Manager UI, Resource
  Manager UI abstractions, host installation, Control Plane services, and
  provider UI/runtime integration boundaries.
- Added a CloudShell architecture document describing CloudShell UI as the
  extensible shell application, the Control Plane as the backend application,
  and extensions such as Resource Manager as integrations that can plug into
  both layers through shared concepts.
- Consolidated host topology, capability package, extension surface, and
  workload terminology into the architecture document, with system design,
  domain model, and hosting guidance now referencing that conceptual model.
- Clarified that Resource Manager UI extensions should depend on Resource
  Manager/UI abstractions and stable shared components instead of referencing
  the concrete CloudShell UI host package solely for contracts or reusable UI.
- Clarified that CloudShell UI should stay isolated from extension
  implementations, consuming contributions through extension points,
  abstractions, shell services, and adapter layers rather than exposing shell
  internals as the integration model.
- Clarified that extension-facing UI contracts should remain above the
  concrete component stack so another CloudShell UI implementation can consume
  the same public abstractions and services, then render them with its own
  presenters.
- Clarified the application-resource abstraction direction: built-in
  application providers dogfood shared process/container lifecycle,
  containment, runtime-state, and orchestrator-managed sub-resource
  infrastructure before that base is promoted as a stable extension point.

### 2026-06-21

#### Changed

- Documented the resource-centered product principle that CloudShell should
  expose established cloud-native concepts and user intent instead of copying
  provider legacy taxonomies, while keeping provider-native details available
  for resource-specific inspection and diagnostics.
- Documented that CloudShell is a hosting platform that doubles as a local
  development tool, with the same Control Plane, Resource Manager, resource
  model, and provider extension patterns running locally or in an on-premise
  environment.
- Resource overview now summarizes concrete endpoint mappings and resolvable
  HTTP/HTTPS DNS name mappings, and the common Resources list prefers a
  resolvable DNS name mapping before falling back to the primary endpoint.
- Resource Manager now restores active lifecycle transition indicators from
  recent resource activity when users leave and return to resource list or
  detail views during a start, stop, pause, or restart action.
- SQL Server resources now expose a reconcile-database-access action, and the
  local SQL Server provider can apply CloudShell read/write database grants for
  resource identities by creating provider-owned contained database users and
  read/write role memberships for declared databases before reporting
  provider-side grant effectiveness.
- Users and Extensions now live as common Settings sections, with the shell
  topbar settings cog as the primary entry point instead of a Platform
  navigation group.
- Composition section registrations now carry grouping attributes, and the
  common Settings page uses them to group General settings separately from
  Resource Management settings without adopting sidebar-style collapse
  behavior.
- Resource Management settings in the common Settings page are now split into
  separate General and Orchestration sections instead of embedding the old
  Resource Manager settings summary/navigation surface.
- Embedded Resource Management settings now defer to the common Settings
  section header so the selected section title is not shown twice.
- Documented future Control Plane scale-out around API replicas, a
  lease-backed primary controller, and independent worker processes for
  subsystems such as log ingestion, telemetry, health polling, notifications,
  and provider reconciliation.
- Documented a future IoT and edge-device direction where device provisioning
  uses enrollment evidence plus cryptographic proof, reconciles devices into
  the resource graph, binds device principals through the identity model, and
  lets Resource Manager act as the development and diagnostics cockpit.
- Mapped-resource DNS surfaces now render name mappings as endpoint anchors
  only when CloudShell can resolve the mapped target endpoint as HTTP/HTTPS,
  while name-mapping and DNS-zone overviews keep the name mapping itself
  distinct from the resolved target URL. Application overview endpoint rows
  also show DNS source metadata as muted text instead of appending it to the
  URL.
- Resource details now tolerate route-bound resource view segments that arrive
  as part of the resource id, so direct links such as `/resources/{id}/dns`
  still resolve the resource before selecting the registered view.
- Host-scoped shutdown now performs defensive cleanup for control-plane-scoped
  container workloads even when their local runner process already exited, and
  control-plane-scoped container apps remove replicas directly with force.
- Local process runner debug logs now include explicit process-handle release
  messages after tracked process exit observation and runner disposal.
- Local process runner recovery now treats persisted control-plane-scoped
  processes as startup cleanup targets only, while detached processes remain
  eligible for restart reattachment.
- Local process runner pre-start commands now terminate their process tree when
  canceled and log the released process handle.
- Container host command helpers now dispose command processes through a
  common release path and log that release even when cancellation interrupts a
  Docker/Podman command.
- Application providers now release tracked container process handles as soon
  as an exited tracked process is observed instead of retaining them until
  provider disposal.
- Docker host client create/dispose diagnostics now use Debug level, matching
  the process-oriented container host command logs.
- Docker provider shutdown now cancels active discovery refreshes before
  disposing cached host clients, waits for refresh quiescence, and logs when a
  Docker refresh does not stop within the configured request timeout.
- Docker integration smoke coverage now exercises graceful Application
  Topology host shutdown and verifies the SQL Server container is removed.
- Observability and log views now use resource-name fallbacks instead of raw
  resource IDs when a telemetry/log source references a resource that is not
  present in the current resource snapshot.
- Trace and metric selection warnings now use resource-name fallbacks for
  missing telemetry scopes instead of leading with raw resource IDs.
- Resource Manager relationship pills, restart prompts, and the observability
  overview now use resource-name fallbacks instead of raw resource IDs when
  the referenced resource cannot be resolved.
- DNS and name-mapping Resource Manager views now use resource-name fallbacks
  for unresolved target and provider resources instead of showing raw resource
  IDs in routine metadata.
- Re-aligned the local-development MVP queue around Application Topology
  repeatability, resource-name-first UI messages, exposure/name-mapping link
  clarity, host-scoped lifecycle cleanup, process/Docker diagnostics, guarded
  force-release recovery for stale runtime ownership, and app-page
  observability before broader platform work.
- Metrics views now present recent metric points in a structured table with
  stable source, metric, value, and attribute columns instead of a compact
  log-style stream.
- Metrics views can now render appsettings-configured resource metric panels
  as live indicators or recent-history line charts, with the raw metric stream
  available as a separate Metrics subview.
- The Application Topology sample now configures basic request count and
  request duration metric panels for its frontend and API resources.
- Traces and telemetry metric points now support an appsettings opt-in
  database store with per-resource retention limits, and Application Topology
  enables it for persisted debugging history.
- Application provider logs now default to session-only memory storage and can
  opt into bounded plain-file persistence with retention limits and optional
  per-day file splitting; Application Topology enables file-backed application
  logs explicitly.
- The logging proposal now identifies `ResourceLogSource` as the resource-model
  declaration and projected `LogSource` as the Control Plane abstraction for
  listing, querying, streaming, parsing, and rendering logs.
- Log source abstractions now define resource-owned source declarations,
  projected Control Plane sources, source format, storage, and capability
  metadata, with compatible projection from existing log descriptors.
- Log source declarations now track source origin and configuration metadata,
  and application resources advertise the `logs.sources` capability for future
  capability-driven log source configuration.
- Log sources now distinguish discovery/default/custom purpose, and resources
  expose a `SupportsLogSources` helper for the `logs.sources` capability.
- Resources now carry `ResourceLogSource` declarations, and application
  resources declare their default console log source for Control Plane and
  CloudShell discovery.
- The logging proposal now treats volume-backed file logs as source access
  metadata, separate from universal log persistence.
- Log source declarations now announce availability so live-only sources can be
  distinguished from persisted or provider-backed sources.
- The Control Plane API and remote client now expose log-source discovery by
  projecting resource-declared sources and provider descriptors into
  `LogSource`.
- The Logs explorer now uses projected `LogSource` metadata for source kind,
  format, and availability labels while keeping descriptor-based read and
  stream operations in place.
- Log descriptor API responses now carry source kind, format, storage,
  capability, origin, purpose, and availability metadata so descriptor-based
  consumers stay aligned with log-source discovery.
- `ILogProvider` can now expose projected `LogSource` metadata directly, with
  descriptor-backed providers bridged into source discovery by default.
- `ILogSourceSession` now represents the provider-owned runtime access context
  used when reading or streaming a projected log source.
- The Control Plane domain API, HTTP API, and remote client now expose
  source-addressed log metadata, read, and stream operations under
  `log-sources`.
- `ILogStore` now exposes source-addressed log read and stream operations,
  keeping descriptor-named methods as compatibility aliases.
- `ILogProvider` can now open log sessions from a resolved `LogSource`, so
  providers can use source metadata and configuration when materializing
  sessions.
- Log provider resolution now asks active providers whether they can open a
  resolved source before requesting a session, enabling resource-declared
  sources to be handled by provider capability.
- `ILogStore` can now explicitly materialize disposable log-source sessions for
  Control Plane read, polling, streaming, and future transport lifecycles.
- The Logs explorer and resource detail surfaces now list projected log
  sources, including source-only declarations from resource kinds, and read
  through source-addressed log operations.
- The Logs explorer now shows a compact log-source inventory with source,
  kind, format, availability, capabilities, and open actions before the
  selected source stream, routing Activity sources to the resource Activity
  view instead of a non-selectable log stream.
- The Logs explorer no longer crashes the Blazor circuit when log scrolling
  interop races with disposal during source changes or live updates.
- The Logs explorer now separates Stream and Sources views, keeps source
  inventory out of the live stream, labels merged log entries with their
  source/resource, and keeps wrapped log rows following the latest entries.
- Merged Logs explorer views now support route-backed source filters so
  users can choose which operational log sources participate in the `All logs`
  read and history view.
- The Logs explorer Sources view now lets the source inventory fill the normal
  viewer space with vertical scrolling and lets long source labels wrap instead
  of clipping the column.
- Resource-scoped log source discovery, reads, and streams now enforce both
  the common logs permission and resource read access, while provider-owned
  sources remain gated by the common logs permission.
- Resource activity logs are now projected by the built-in provider as native
  `LogSource` records, with descriptor-shaped logs retained as compatibility
  projections.
- Log source listing now has an explicit catalog/contributor abstraction:
  `ILogSourceCatalog` merges resource declarations, source contributors, and
  descriptor compatibility projections, while `ILogProvider` remains
  responsible for managing/opening sources and materializing sessions.
- Docker host/container resources and Configuration Store/Secrets Vault
  service resources now declare provider-owned default log sources.
- Resource inventory, Observability landing, Docker container, and application
  overview surfaces now use projected log sources for log availability and
  navigation.
- Logging documentation now describes `ResourceLogSource` declarations and
  projected `LogSource` records as the current listing model, with
  `LogDescriptor` retained as compatibility.
- The Logs explorer now uses projected `LogSource` records directly instead of
  a descriptor-shaped compatibility view model.

### 2026-06-20

#### Changed

- Resource action-readiness diagnostics now trim redundant current-resource
  prefixes from blocked reasons so resource pages show concise local dev
  preflight feedback.
- Observability navigation, page titles, and routes now use Dependencies and
  Service map.
- Dependency auto-start errors now describe dependency paths with resource
  display names and resource names instead of internal resource IDs.
- Resource relationship graphs now expose related resource actions for opening
  the resource, activity, logs, and traces from dependency/dependent nodes.
- Resource relationship graphs now include related resource health and
  readiness details in dependency/dependent summaries when available.
- Resource details now include a Management **Health** tab for resources with
  configured health checks, showing latest status, individual probes, and a
  manual refresh action.
- Application and generated resource overviews now link directly to the
  resource-scoped **Health** tab when the resource declares health checks.
- Application overviews now link Logs and Traces diagnostics to the
  resource-scoped tabs instead of global observability filters.
- Application overviews now describe configuration and secret reference
  metadata with resource labels and friendly resource-identity labels instead
  of leading with raw resource IDs.
- Resource detail headers now use the readable resource name in the subtitle
  while keeping the canonical Resource ID visible in detail sections.
- Trace span details now use resource labels for resource links instead of
  showing raw resource IDs as the link text.
- Health views now share a resource health history chart backed by retained
  resource health snapshots, and the resource-scoped Health tab auto-refreshes
  while open.
- Resource health history now renders separate timeline charts per configured
  health check so degradation times are visible without mixing checks into one
  combined chart.
- Resource Health tabs now appear for resource types that support health
  checks even before a resource has registered health check endpoints.
- Documented weak projected-resource references and reusable Resource Manager
  selector components as deferred model/UI design work beyond the immediate
  local-development MVP slice.
- Documented status-page-style common Health aggregation as deferred work that
  needs explicit health scopes beyond ordinary resource groups, while
  resource-scoped Health stays focused on the selected resource.
- Re-aligned the MVP roadmap around Application Topology confidence,
  app-centric Resource Manager reliability, readiness diagnostics, and pausing
  new shell-composition work unless it stabilizes current surfaces.
- Refined the shell composition direction around a CMS-like layout/content
  engine with dynamic composition, separate navigation and addressable content
  hierarchies, content-ID link resolution, Razor-owned routing, slots, section
  containers, section outlets, and Resource Manager tabs as one
  renderer-specific adapter.
- Composition menu targets now distinguish addressable artifact IDs from
  direct href targets, and CloudShell Hosting can project legacy shell
  navigation items into the composition main menu as a migration bridge.
- The CloudShell sidebar now renders through a composition-backed Fluent menu
  presenter, while the standalone Composition Sandbox demonstrates a
  Bootstrap menu presenter that interprets namespaced icon attributes with
  Bootstrap Icons.
- Resource Manager now contributes its settings surface into the common
  composition-backed CloudShell Settings page while keeping the direct
  `/resources/settings` route available.
- Resource Details now uses the shared shell tabbed layout component while
  preserving Resource Manager tab grouping, generated views, and invalid-tab
  recovery behavior.
- Custom shell views now use the same shared shell tabbed layout as Settings
  and Resource Details, and the layout exposes neutral shell CSS hooks while
  keeping Resource Manager compatibility styles.
- The CloudShell Fluent navigation presenter now consumes composition menu item
  projections and renders module ownership metadata for root and child menu
  items.
- Composition-backed sidebar menu styling now lives with the menu presenter so
  parent items with sub-items keep their custom row, toggle, and child-list
  layout under Blazor CSS isolation.
- Composition-backed section tabs now keep selected section state in sync with
  child-address routes and parent-address fragments so tab content updates on
  the first click.
- The legacy shell navigation bridge now targets the composition Settings page
  by page ID while leaving other legacy shell items on direct href targets.
- The shell-owned Overview, Users, Extensions, and Settings pages are now
  registered as composition page targets so core navigation can resolve
  through stable page IDs during the menu migration.
- The common Settings page now resolves nested section navigation and direct
  settings `SectionId` targets through `/settings/{section}`.
- Composition-backed section layouts now show a not-found empty state for
  unknown section route/query selections instead of silently opening the first
  section.
- CloudShell Fluent surfaces can now use a composition-aware anchor component
  that resolves page and artifact targets through the composition registry.
- The Home dashboard's Fluent Resources and Health actions now resolve
  registered Resource Manager page IDs through composition targets.
- The Platform section on the common Settings page now resolves Users and
  Extensions links through composition page targets instead of querying the
  legacy shell catalog directly.
- Composition menu registrations can now be contributed by multiple modules
  and merged by menu/group ID, and Resource Manager contributes its Resources
  and Health sidebar items directly into the composition main menu.
- Core shell navigation now contributes Overview, Settings, Users, and
  Extensions directly into the composition main menu, leaving the legacy shell
  navigation bridge for unmigrated extension navigation items.
- Composition artifacts now carry neutral authorization metadata for
  permissions, policies, roles, and claims; the CloudShell Fluent sidebar
  evaluates menu, group, and item permission metadata from the graph.
- Observability navigation now contributes its Overview parent item and Logs,
  Dependencies, Service map, Traces, and Metrics child items directly into the
  composition main menu with graph-encoded permission requirements.
- Custom card-like and tab-like navigation links now suppress hover underlines
  when their own border or background state already communicates hover.
- Missing configuration and secret references now fall back to resource names
  instead of full resource IDs in app environment summaries and selectors.
- Application overview, generated overview, and generated endpoint summaries
  now use resource-name fallbacks for unresolved related resources.
- The Traces resource detail panel now leads with the readable resource name
  while keeping the canonical resource ID as a secondary field.
- The Resources list details blade now uses resource-name fallbacks for
  unresolved endpoint mappings, load-balancer targets, and name providers.
- Resource Manager settings now describe the non-display-name label mode as
  resource names instead of resource IDs.
- Control Plane startup, lifecycle, identity provisioning, and Resource
  Manager diagnostics now use resource names in human-facing messages instead
  of leading with canonical resource IDs.
- Programmatic resource startup now logs a clear start/completion summary and
  keeps provider warning/error diagnostics at warning/error levels.
- Configuration, host-configuration, and Secrets Vault resource declarations
  now keep resource names separate from display names so lifecycle and startup
  diagnostics use the actual resource name.
- The Application Topology sample app settings now expose debug-level
  Resource Manager local process and Docker host diagnostic category toggles.
- Added provider coverage for control-plane-scoped container cleanup so stale
  stable container names are removed before start and stopped containers are
  removed during shutdown/stop cleanup.
- Executable-backed sample smoke tests and provider process tests are now
  categorized as integration tests, with Docker-dependent smoke tests also
  carrying `Category=DockerIntegration`.
- Local process tracking now drops exited in-memory process entries after the
  first observed exit so shutdown and stop checks do not repeat the same debug
  log line.
- Lifecycle, dependency auto-start, and host-scoped shutdown messages now use
  qualified resource labels when a display label differs from the resource name,
  keeping cascading local-dev start and shutdown flows easier to distinguish.
- Docker-backed application operations now log container-host command start,
  completion, and release messages at debug level with the full command
  arguments.
- Local executable and project-backed application operations now log
  process-level start, exit, stop, shutdown cleanup, and recovery details at
  debug level underneath the resource events, while failed or non-zero process
  exits remain warnings.
- The UI Extension Host sample now contributes its sample workspace sidebar
  item through the composition main menu instead of legacy shell navigation.
- CloudShell Hosting now exposes `builder.AddCompositionModule(...)` for
  extension-owned composition modules, keeping extension authoring off direct
  service collection registration.
- Resource Details now projects Resource Manager tabs into the shared tabbed
  layout through a focused Resource Manager adapter instead of keeping tab
  grouping rules inline in the page.
- Resource Details now has a canonical parameterized composition page target
  and uses composition link resolution when switching resource tabs.
- Resource Manager resource links now have a shared composition-backed helper
  for resolving Resource Details URLs, with Health and Resource Graph using
  the canonical page target.
- Resource Manager, dashboard, logs, and observability links to Resource
  Details now resolve through the shared composition-backed helper, leaving
  legacy route construction as the fallback path inside that helper.
- Composition section outlets now declare parent or child address mode so
  child sections can either share the parent address or own short child address
  values, with Blazor link resolution projecting those modes into the current
  route conventions.
- The common Settings composition outlet now opts into child addresses, so
  direct settings section targets resolve to `/settings/{section}` instead of
  page-local fragments while the Settings renderer decides how to present the
  sections.
- The plain Blazor composition tab outlet now uses section target resolution
  for tab links and can select sections from child-address routes or
  parent-address fragments.
- Plain Blazor composition now includes a section navigation component that
  renders normal anchors to registered sections, enabling page-local hash
  deep links for parent-addressed sections.
- The composition sandbox now demonstrates section deep links with CSS-only
  smooth scrolling and a target highlight.
- Composition tab renderers now select sections through child addresses or
  fragments instead of reserving a query-string parameter for tab state.
- Legacy custom shell views now use URL fragments for local menu item
  selection, matching the parent-addressed composition section convention.
- The shared CloudShell tabbed layout now renders route-backed tab items as
  plain links with real hrefs because the layout needs full row-level CSS
  control that the Fluent anchor wrapper does not expose cleanly.
- The plain Blazor composition menu and sandbox Bootstrap presenter now mark
  the active menu item from the resolved page or section target.
- The CloudShell Fluent composition tabbed layout now resolves non-default
  section navigation through section targets instead of duplicating route
  parameter construction in the UI adapter.
- Resource Manager static page links for graph, add resource, create group,
  templates, settings, and Resources recovery states now resolve through the
  shared composition-backed helper with legacy routes kept as fallbacks.
- Documented parent-scoped address projection for nested section navigation,
  where a page or section outlet can declare whether child sections share the
  parent address or own child address values independently from the renderer
  that presents them.
- Documented the future composition-aware Blazor router as the path toward
  route declarations sourced from the composition graph instead of duplicated
  `@page` directives.
- Composition links are now exposed as `CompositeAnchor`, support unmatched
  anchor attributes, and render a customizable unresolved placeholder instead
  of a broken `href="#"` when an artifact target cannot resolve.
- Default Blazor composition components now document their attribute-splatting
  behavior, and `CompositionMenu` supports unmatched attributes on its `<nav>`
  root plus class parameters for menu markup customization.
- The common Settings page now renders composition sections through a
  CloudShell-specific tabbed-layout adapter, keeping section projection,
  selection, link resolution, and dynamic section rendering reusable.
- CloudShell's main layout now hosts the composition context in pass-through
  mode so composition-registered pages receive cascaded context without
  blocking legacy routes that are not registered yet.
- Resource Manager now registers its static shell pages as composition pages,
  leaving parameterized resource detail routes on the existing route helpers
  until the Resource Manager details URL shape is migrated separately.
- Composition link resolution now materializes matching route-template values
  into path segments, omits missing optional route segments, and leaves
  remaining route values as query parameters.
- Shell tab links now suppress browser link underlines on hover and focus,
  because the tab item itself provides the hover and active treatment.
- Resource Manager static navigation routes now use shared
  `ResourceManagerRoutes` constants for add-resource, resource-group,
  templates, and settings links.
- Resource Details now generates `/resources/{resourceId}` and
  `/resources/{resourceId}/{view}` links by convention while preserving the
  legacy `/resources/{resourceId}/details?tab=<group>:<view>` route shape.
- The shared shell tabbed layout can now carry composition module ownership
  metadata from composition-backed section tabs to rendered tab buttons and
  panels.
- CloudShell UI Extension Host now includes an isolated shell-composition
  sandbox with sample-local typed IDs, a registry, composition context host,
  menu renderer, section container, and section outlet so the layout/content
  model can be explored without changing the core shell APIs.
- The UI composition sandbox now includes a link component and target
  abstraction that resolve page and section IDs into routes, query strings, and
  fragments.
- The UI composition sandbox now uses a Blazor layout-hosted composition root
  that resolves the current routed page to a content ID and cascades context to
  nested menus and section outlets.
- Clarified that the composition engine is a reusable Blazor composition model
  that CloudShell uses for its shell surfaces, not something limited to
  CloudShell UI.
- Documented the eventual shell-composition integration path: after the
  isolated UI Extension Host sandbox proves the model, the composition root
  should move into the core CloudShell main layout so integrating services can
  target shell-provided IDs.
- Added initial `CoreShell.Composition` and
  `CoreShell.Composition.Blazor` libraries plus a clean Blazor
  Composition Sandbox sample that demonstrates the engine outside CloudShell
  Hosting with plain Bootstrap styling and no CloudShell extension adapter.
- The Blazor composition library now includes a plain `TitleOutlet` component
  that renders the title for the current composition page from the cascaded
  composition context.
- The core composition registry now has focused tests for route normalization,
  target link resolution, section ordering, menu registration, duplicate ID
  validation, and extendable section outlet validation.
- The standalone Composition Sandbox now includes a second registered Blazor
  page to prove page-to-page navigation through composition page IDs.
- Added current-state UI composition documentation covering the two
  composition libraries, typed IDs, registry registration, plain Blazor
  components, link resolution, the standalone Bootstrap sample, validation,
  and explicitly deferred extension/CMS behavior.
- The Composition Sandbox now includes a dashboard route with a sample-owned
  Bootstrap grid section outlet so layout renderer patterns can be explored
  without changing the core composition libraries.
- The Composition Sandbox now includes a settings route that uses the reusable
  composition tab section outlet with a normal `section` query parameter for
  selected named-section state.
- Hardened the experimental composition docs and registry tests around named
  sections, section-link route parameters, duplicate section IDs, and deferred
  localization/module ownership.
- Documented the shell composition direction for composed ID value types,
  builder-created modules, mountable `CompositionModule` lifecycles, and a
  future descriptor/instance/projection split for serializable artifacts.
- Added the first composition module boundary: `CompositionModuleId`,
  `CompositionModuleBuilder`, module assembly APIs, registry creation from
  modules, and tests for module identity, composition, and duplicate module
  validation.
- Added an in-memory `CompositionEngineHost` that mounts and unmounts
  composition modules by rebuilding the active registry projection, with tests
  for successful mounts, failed duplicate mounts, unmounts, and missing module
  removals.
- Added first-pass composed ID factories for composition modules, menus, menu
  sections, menu items, pages, section outlets, and sections so child IDs can
  be derived from parent IDs without string concatenation.
- Added first-pass composition descriptor records and mapping helpers for
  modules, pages, menus, menu sections, menu items, and sections, including
  JSON round-trip coverage for the serializable descriptor shape.
- Added descriptor-to-module rehydration through a host-provided component
  type resolver so persisted component type names do not directly activate
  runtime components.
- Added first-pass composition projections for pages, menus, and sections that
  preserve the owning composition module ID for diagnostics and future
  renderer-specific views.
- Updated the plain Blazor composition menu, link, stacked section, and tabs
  renderers to consume module-owned projections and expose module ownership
  through `data-composition-module` attributes.
- Added explicit section outlet artifacts with `IsExtendable` validation so
  modules can only add sections to extension points that the outlet owner has
  marked as extendable. Permissions and visibility remain future dynamic
  policy layers.
- Composition Blazor outlets and title rendering can now resolve page context
  from cascade, an explicit page ID, or the current route, keeping the base
  components viable for static SSR, interactive server, WebAssembly, and mixed
  render-mode hosts.
- Added a separate `PageTitleOutlet` that wraps Blazor `PageTitle`, keeping
  visible page-header rendering separate from document-title rendering.
- Added Blazor DI helpers for registering multiple `CompositionModule`
  instances before assembling the composition registry, and updated the
  sandbox to use separate host and sample-extension modules.
- CloudShell UI now registers the composition engine services during
  `AddCloudShellUi()`, and the UI Extension Host sample registers a passive
  composition module for its sample workspace page as the first shell
  integration seam.
- The Blazor composition library now includes reusable page and tabbed-page
  layout components, and the standalone Composition Sandbox settings page uses
  the tabbed-page layout to prove the pattern before CloudShell adopts it.
- CloudShell Hosting now includes a reusable resource-details-style tabbed
  layout component and a common `/settings` page backed by composition
  sections for the initial shell and platform settings surfaces.
- Composition modules now have typed section-outlet extension points, typed host
  context module registration, and an `Extend(...)` API for cross-module
  contributions to published extendable section outlets.
- Composition pages now track whether they are extendable, and the registry
  validates that extension-owned section outlets can only target extendable
  pages. The composition docs also distinguish future `CanBeReplaced`
  artifact policy from extension.
- Composition section outlet extension now returns a limited extension builder,
  and the composition docs describe declaration builders, extension builders,
  and runtime projections as separate views over the same artifact model.
- Composition menus now use `MenuGroup` terminology for named item groups,
  support root menu items, grouped items, sub-items, permission metadata,
  namespaced attributes such as icon, and direct href targets, and the registry
  now maintains typed lookup maps for composition artifacts.
- Moved the composition proof direction away from the UI Extension Host sample:
  CloudShell extension integration should adapt to the core composition graph
  only after the standalone app structure is credible.
- Refreshed the local-development MVP target around Application Topology
  confidence, immediate resource relationship comprehension, readable
  Resource Manager labels, app-centric diagnostics, and focused readiness
  hardening.
- Dashboard failed request rows now reuse the trace severity treatment: entry
  span failures render as red failure rows, while traces with failed child spans
  render as yellow attention rows.
- Log views now keep initial and streaming auto-scroll requests pending across
  render frames so the viewer scrolls to the latest entry after the nested log
  list is attached.
- Unauthenticated request-bound resource operations now record activity with
  the generic `user` actor instead of falling through to system activity, while
  background work without a request context remains system-owned.
- ResourceHost sample smoke coverage now verifies that an in-memory user
  principal grant is visible in the Resource Manager Access control tab.
- SQL Server Add Resource and Configuration views now use SQL service language
  and hide provider runtime image/host settings behind advanced controls instead
  of presenting the resource as a container app.
- SQL Server **Databases** now merges declared database intent with a read-only
  live query against the running instance so Resource Manager can show whether
  declared databases exist and list additional databases on the server.
- SQL Server startup now creates missing declared databases for the local
  provider, and ApplicationTopology now connects its API to the declared
  `application_topology` database while keeping SQL grant-to-user
  materialization explicit future work.
- SQL Server **Databases** now keeps live databases in the normal list and
  shows a separate missing-declarations section only after runtime verification
  proves declared databases do not exist on the server.
- SQL Server overview now warns when database access grants are modeled in
  CloudShell but have not been materialized as SQL Server users or roles yet.
- SQL Server Access control now shows the same provider-side materialization
  warning before users assign database grants.
- SQL Server identity/access documentation now makes requested-versus-effective
  database grant status the next step before provider-owned SQL user and role
  materialization is treated as working access.
- Managed SQL Server proposal now documents the Azure-style identity boundary:
  identity brokers provide authentication artifacts, while SQL Server providers
  materialize SQL-side users, roles, or external mappings.
- Resource Manager now exposes provider-backed permission-grant status, and SQL
  Server Access control uses it to show database grants as requested but not
  yet effectively applied by the SQL Server provider.
- Access control grant rows now include provider status details so SQL Server
  grants explain why requested access has not been applied.
- SQL Server resource overview now leads with SQL service details instead of
  generic container image, revision, and host placement fields.
- Managed SQL Server and identity/access proposals now mark
  requested-versus-effective grant status as implemented and keep SQL-side
  login, user, role, and drift inspection as the remaining provider work.
- Resource Monitoring tabs now auto-refresh while open by default and only
  show the manual Refresh command when auto-refresh is disabled.
- Application action-readiness messages now use the resource name instead of
  leading with internal resource IDs.
- Application setting and secret grant diagnostics now use displayed resource
  labels for the referenced resource and the calling identity.
- Configuration and Secrets reference resolution errors now use the existing
  store or vault name instead of repeating the resource ID.
- Setting and secret resolution context can carry a readable identity display
  name so provider denial messages do not need to expose principal resource IDs.
- SQL Server grant warnings now render through the custom CloudShell
  `ProcedureMessage` styling instead of the default Fluent message bar.
- Account setup, sign-in, and local user feedback now use the same custom
  `ProcedureMessage` styling as Resource Manager feedback.
- Trace views now distinguish OpenTelemetry error spans from spans and trace
  summaries that only contain error spans, using red error treatment for the
  failing span itself and a softer attention treatment for recovered or
  fallback flows.
- Recent trace summaries now default to newest-first ordering and expose sort
  options for newest, longest duration, and errors first.
- The global Traces view can now show an aggregate **All sources** list while
  keeping trace detail links scoped to the trace entry resource.
- Application Topology sample now includes an `/upstream/fallback` endpoint
  that preserves one trace across a failed upstream attempt and successful
  recovery path.
- Resource health polling now waits until the Control Plane host has started,
  suppresses repeated polling failure logs until polling succeeds, and routes
  Resource Manager lifecycle, process, and health-probe logs through dedicated
  CloudShell logging categories that hosts can tune through appsettings.
- Docker provider discovery and container-host commands now honor shutdown
  cancellation by stopping refresh work, disposing cached Docker clients, and
  killing canceled Docker CLI processes instead of leaving host connections or
  commands alive across repeated CloudShell host restarts. Docker host client
  creation/disposal and Docker CLI process start/exit/kill events are now
  logged through the Resource Manager Docker host lifecycle category.
- Resource list rows now show a warning triangle for a potential bad state
  when a resource is in a non-running lifecycle state but its latest health
  checks are still reporting healthy.
- Resource Manager now has a D3-powered resource dependency graph page linked
  from Resources, showing visible resources, endpoint summaries, lifecycle
  state, and `DependsOn` relationships.
- Resource Manager severity indicators now use a shared Fluent icon mapping:
  warning triangle, information circle, success check circle, and error circle,
  with filled variants available for higher-emphasis contexts.
- Application Topology now sends frontend and API HTTP request count and
  duration metrics to CloudShell metric ingestion so they appear in
  Observability and each application resource's Metrics tab.
- Observability log, trace, and metric source selectors now use Resource
  Manager display labels when available while keeping canonical resource IDs in
  detail fields.
- Trace and metric views now share a Resource Manager resource-source selector
  component so resource option formatting stays consistent across
  observability views.
- The Logs resource filter now uses the same Resource Manager source selector
  path as trace and metric sources, including preformatted resource labels for
  sources whose resource projection is unavailable.
- Trace and metric unavailable-resource messages now use the Resource Manager
  display label when the requested resource exists but does not expose that
  telemetry signal.
- Logs unavailable-resource messages now use the Resource Manager display label
  when the requested resource exists but has no registered log sources.
- Request graph and request map resource subtitles now honor the Resource
  Manager display-name preference instead of always preferring display names.

### 2026-06-19

#### Changed

- SQL Server service resources and projected SQL database child resources now
  use distinct Resource Manager icons so the server and database levels are
  visually distinguishable.
- SQL Server resources can now declare projected databases through
  `DeclareDatabase(...)`. The application provider projects those databases as
  provider-managed `application.sql-database` child resources and adds a SQL
  Server **Databases** tab so Resource Manager can display them without
  exposing generic container-app controls.
- SQL Server can now be declared through a provider-owned `AddSqlServer(...)`
  builder that projects `application.sql-server` as a service resource while
  keeping the local runtime container-backed. ApplicationTopology and
  ContainerHost samples now use that builder, ApplicationTopology records SQL
  Server database read/write grant intent for the API identity, and SQL Server
  resource pages no longer expose generic container-app Deployment or Scale
  tabs by default.
- Application Topology smoke coverage can now exercise the SQL-inclusive
  runtime path when Docker and the local SQL Server image are available,
  proving frontend-to-API, settings, secrets, and API-to-SQL connectivity
  without forcing a container image pull in default test runs.
- Application Topology smoke coverage now starts the project-backed API and
  frontend resources and verifies that the deliberate frontend-to-API failure
  path returns correlated ProblemDetails without requiring Docker or SQL
  Server.
- Application Topology intentional failure responses now include trace,
  resource, sample-failure, and upstream-status ProblemDetails extensions so
  failed runtime requests can be correlated with Resource Manager traces and
  logs.
- Refreshed Application Topology sample documentation to separate already
  covered local-development MVP proof areas from the remaining scenario
  additions.
- Application Topology documentation and smoke coverage now reflect the current
  local-hostname workflow: use the Local DNS resource's **Reconcile name
  mappings** action instead of manually editing host mappings outside
  Resource Manager.
- Container App Deployment smoke coverage now verifies that resources declared
  with `Persist(overwrite: true)` are projected and rendered as persisted
  declarations rather than transient startup declarations.
- Application Topology smoke coverage now verifies that stopped project-backed
  apps surface Control Plane health feedback on the resource page and in the
  Health workspace.
- Clarified that local-development MVP work should be planned and verified
  through concrete use cases that combine scenario proof, Control Plane
  feedback, Resource Manager surfacing, and app-centric diagnostics.
- Re-evaluated the local-development MVP target after the recent readiness
  hardening slices: Control Plane feedback and Resource Manager surfacing
  remain core quality, while the urgent work now returns to Application
  Topology proof and the full app-centric developer experience.
- Refreshed the MVP execution order around the current local-development
  target: Application Topology confidence, app-centric Resource Manager
  workflows, readiness diagnostics before failure, settings/secrets/identity
  clarity, persisted-state handoff, and release hardening.
- Realigned the current MVP decision filter around the repeated local
  app-development loop: run, understand, diagnose, and persist a realistic
  distributed application from Resource Manager before opening new platform
  fronts.
- Refreshed the local-development MVP goal and roadmap to frame Resource
  Manager as a solid but not overbuilt app-centric developer cockpit, with
  `Persist()` as a state handoff and deployment left to the future
  orchestrator API.
- Documented the post-MVP shell composition direction: CloudShell UI should
  become an independently useful extensible shell platform with menu groups,
  child items, pages, standard settings, notifications, named content areas,
  and Resource Manager alignment with generic shell primitives. This follows
  [ADR-20260619-002](ADR.md#adr-20260619-002-make-cloudshell-ui-a-generic-extensible-shell).
- Built-in identity persistence is now configured under
  `Identity:BuiltIn:Persistence` with its own provider and connection string,
  and Resource Manager persistence rejects sharing the same database with the
  built-in identity store. This follows
  [ADR-20260619-001](ADR.md#adr-20260619-001-keep-built-in-identity-persistence-separate-from-resource-manager-persistence).
- Resource detail pages and resource-list blades now show the latest
  unsuperseded resource lifecycle/action failure below status and health
  indicators, with a short message and a link to the resource Activity tab.
- Resource Manager primary labels, alerts, and resource reference pickers now
  prefer resolved display names or resource names instead of resource IDs when
  a referenced resource is available.
- Resource monitoring views now refresh automatically while open and expose an
  auto-refresh toggle while keeping manual refresh available.
- Resource overview relationship sections now use a shared immediate
  relationship graph that shows direct dependencies, the current resource, and
  resources that depend on it, with application overview using the same
  component.
- Identity grant and provisioning rows now use display-name-aware resource
  identity labels, including the resource name when needed to disambiguate.
- Application overview readiness now follows the resource state and shows the
  relevant Start or Restart preflight instead of always preferring Start.
- Container app replica rows now avoid showing internal runtime resource IDs
  when the container name, revision, materialization, and host already identify
  the projected replica.
- Storage and volume relationship rows now prefer display labels and resource
  type metadata over raw resource IDs when listing owned volumes and volume
  consumers.
- Added a shared resource display-label helper and adopted it in identity,
  access control, storage, and volume views to reduce duplicated label
  formatting logic.
- Added a shared resource state display helper so dashboard, Resource Manager
  pages, and the state indicator use one lifecycle-state CSS mapping.
- Adopted the shared resource display-label helper in application overview,
  app setting references, and volume display helpers to keep app-centric
  resource labels consistent.
- Adopted the shared resource display-label helper in DNS, name-mapping,
  load-balancer, service, storage, volume, and environment-reference forms so
  resource picker labels and ordering share one formatting path.
- Added a shared volume-mount display helper for mount summaries and
  materialization labels, replacing duplicate formatting in application,
  storage, and volume views.
- Added a shared volume display helper for access-mode labels, replacing
  duplicate formatting in volume editors and using the same readable labels in
  volume overview.
- Added a shared application resource display helper for lifetime and
  container-host labels, replacing duplicate formatting across application
  overview and application resource editors.
- Added a shared name-mapping display helper for DNS host, target, exposure,
  provider, materialization, and target-resource matching, replacing duplicate
  formatting across generated resource views, DNS zone overview, resource-list
  blades, and application overview.
- Shared display helpers for volume access modes, volume mount
  materialization, name-mapping materialization, application lifetime,
  container hosts, and application volume mount access now expose localized
  overloads, and Resource Manager views use those overloads for human-facing
  labels.
- ASP.NET Core project-backed applications now report missing project paths as
  Start/Restart unavailable reasons before dispatching `dotnet build`; relative
  paths are resolved from the resource working directory or CloudShell content
  root.
- Local process application resources now report missing configured working
  directories and missing explicit executable file paths as Start/Restart
  unavailable reasons before dispatching the process runner.
- Container app resources now report missing registry credential password
  environment variables as Start/Restart unavailable reasons before attempting
  registry login, without exposing secret values.
- Container app Start/Restart availability now reports unsupported selected
  container host capabilities before provider dispatch: image-backed apps
  require `container.image`, and project-container builds require
  `container.build`.
- Container app Start/Restart availability now also reports unavailable
  selected container host resources and unavailable host credentials before
  provider dispatch.
- Access Control principal search results now render as a vertical list with
  full-width principal rows and disambiguate resource identity display names as
  `<DisplayName> (<resource name>)` when those values differ.
- Added a reusable `ResourcePillLink` component for display-name-aware resource
  relationship pills and adopted it in application overview, generated
  resource views, Access Control, and the resource-list blade.
- Added a reusable `EndpointLink` component for endpoint address rendering and
  adopted it in application overview, generated endpoint/overview views, and
  the resource list.
- Added a reusable Resource Manager diagnostic list component so generated
  resource views, storage overview, and resource-list blades render diagnostic
  rows consistently.
- Added a reusable `GeneratedListItem` component and adopted it for generated
  endpoint, DNS, and identity rows that share the standard title, summary, and
  metadata layout.
- Adopted `GeneratedListItem` in application overview identity, service
  discovery, networking, readiness, and diagnostics summaries while leaving
  custom environment rows unchanged.
- Added a Resource Manager `ResourceListItem` component for resource-icon list
  rows and adopted it in DNS, storage volume, and volume consumer views.
- Added a reusable `ProcedureMessage` component and adopted it across Resource
  Manager procedure, read-only, and compact warning messages.
- Adopted `ProcedureMessage` across application provider warnings and log read
  errors so `procedure-message` markup is owned by one shared component.
- Moved `ResourceStateIndicator` into the shared component package and adopted
  it for application replica state pills in scaling and monitoring views.
- Added a reusable `GeneratedRowActions` component and adopted it for generated
  action rows in identity, access control, endpoints, and application actions.
- Resource Manager now includes a top-level Health workspace that polls
  configured resource health checks at the Resource Manager health-check
  interval, summarizes resource status, and links back to resource details.
- Resource list rows now show a warning triangle for resources with the latest
  unsuperseded lifecycle/action failure so operators can scan the list, click
  the row, and inspect the matching blade failure summary.
- Resource Manager severity callouts now use consistent success, info, warning,
  and error iconography and coloring; hard lifecycle/action failures are
  recorded and displayed as errors while dependency startup warnings remain
  warnings.
- Resource severity is now modeled with the shared `ResourceSignalSeverity`
  abstraction, with `ResourceEvent` using typed severity directly and Resource
  Manager diagnostics using the same severity vocabulary.
- The built-in application provider package no longer registers the legacy
  aggregate `applications` resource provider. Executable apps, ASP.NET Core
  projects, container apps, and SQL Server now register as separate provider
  boundaries while sharing internal application infrastructure.
- Application resource providers now advertise type-specific capability facets:
  generic container apps expose image updates, replica updates, and
  orchestrator service procedures, while executable apps, ASP.NET Core
  projects, and SQL Server keep those container-app facets off their provider
  boundary.
- `ApplicationResourceService` is now treated as shared application
  infrastructure instead of a provider-shaped implementation; provider-facing
  lifecycle, template, declaration, orchestration, and availability facets live
  on the concrete application resource providers.
- Dependency auto-start hard failures now record failed start signals on
  intermediate resources whose own dependencies failed, so a resource such as
  an API can show that SQL Server failed underneath it instead of only the
  originally requested frontend showing the failure.
- Resource procedure results now carry structured success/info/warning/error
  signals. Dependency auto-start warn-and-continue results keep the action
  success message separate from warning signals, and Resource Manager action
  surfaces render those warnings explicitly.
- Generated resource overview diagnostics now include lifecycle readiness
  warnings from Start/Restart capability reasons, so resources without custom
  overview pages still explain blocked local-development preflight checks.
- Resource list detail blades now show the same lifecycle readiness warnings,
  making disabled Start/Restart preflight reasons visible without opening the
  full resource details page.
- Application overview environment references now mask literal values for
  common credential-like names such as API keys, tokens, client secrets,
  credentials, and connection strings instead of only password names.
- Generated environment editors now treat credential-like literal setting and
  environment variable names as sensitive, avoid pre-populating stored values,
  and preserve the stored value when the hidden field is left blank.
- Environment setting updates now preserve structured procedure signals from
  app-setting and environment-variable provider results when the Resource
  Manager combines both updates into one apply response.
- Application overview pages now include an immediate dependency graph with
  links, state/type metadata, and incoming dependents so the app-centric
  Resource Manager path explains local resource relationships, not only a
  dependency count.
- Generated resource overview pages now include direct incoming dependents in
  the Relationships section, so backing resources such as configuration stores
  and secret vaults show which application resources use them.
- Resource list detail blades now render dependencies as display/name-aware
  resource links and include direct incoming dependents in a `Used by` section.
- Application overview pages now use projected display names for related
  resources in dependency, service discovery, networking, environment
  reference, identity grant, and storage mount summaries.
- Observability now includes separate Request graph and Request map views that
  derive OpenTelemetry-style edges from trace parent/child spans, animate
  active request paths in the map, link mapped services back to CloudShell
  resources and request edges back to traces, and show node status from
  telemetry errors or resource lifecycle state.
- The Telemetry workspace now acts as an observability dashboard with linked
  cards for logs, request graph, request map, traces, and metrics, plus
  resource and service summaries from the current telemetry data.
- The CloudShell dashboard now summarizes environment resources, lifecycle
  state, active resource failures, health-check status, failed request spans,
  and operational quick links, refreshing from Resource Manager on the
  configured health-check interval and linking failed requests into traces.
- The CloudShell dashboard now groups failed request telemetry by trace and
  keeps those entries out of the resource system-state list, avoiding duplicate
  dashboard rows for the same request failure.
- Resource health checks now run through the Control Plane, which caches the
  latest health state and can retain opt-in bounded in-memory health snapshots
  or database-backed health snapshots behind a store abstraction so UI clients
  read shared health state instead of probing resource endpoints directly. This
  follows
  [ADR-20260619-004](ADR.md#adr-20260619-004-store-resource-health-as-control-plane-snapshots).
- Resource access is now modeled as ordered effective levels: none, reference,
  read, operate, and manage. `resources.reference` supports locked resource
  references without granting inspection, and shared helpers evaluate the
  caller's effective access from reference, read, action, and manage
  permissions. Programmatic resource declarations can grant typed access
  profiles through `ResourceAccessPermissions`. This follows
  [ADR-20260619-005](ADR.md#adr-20260619-005-model-resource-access-as-ordered-effective-levels).
- Observability now has grouped and signal-specific read permissions:
  `observability.read`, `observability.logs.read`,
  `observability.traces.read`, and `observability.metrics.read`. Control Plane
  log, trace, and metric queries enforce those permissions and filter returned
  telemetry to resources the caller can read, while shell navigation and
  observability pages hide or block unavailable signal areas. This follows
  [ADR-20260619-006](ADR.md#adr-20260619-006-gate-observability-by-signal-permissions-and-resource-read-access).
- The Application Topology sample now includes an intentional frontend-to-API
  failure route so failed request telemetry, traces, and correlated application
  logs can be exercised from the sample.
- Shell navigation parents with sub-items now show a right-aligned collapse
  chevron, and each user's collapsed navigation groups are persisted through
  environment settings.
- ASP.NET Core project resources now use a serialized build step before normal
  startup and run with `dotnet run --no-build`, using the CloudShell host
  content root for relative project paths and working directories. This
  preserves the existing project-path authoring model while avoiding competing
  implicit builds when local project resources share dependencies.
- Built-in local identity sign-in now requires the user's email address, and
  the account sign-in, setup, and sign-out pages opt out of interactive
  routing so their Fluent UI forms can set or clear authentication cookies
  through static SSR posts. In-memory sample users such as Alice can sign in
  from the browser without accepting the programmatic principal key as a login
  identifier, and in-memory users now keep the configured key as the
  CloudShell principal ID while ASP.NET Core Identity uses the user's email for
  sign-in.
- Account sign-in, setup, and sign-out pages now use browser-local language
  and color-scheme selectors instead of the user-scoped interactive shell
  selectors, so they work before the user has signed in.
- Clarified authentication and authorization modes across the docs, including
  permissive local development, local claim-evaluation tests, built-in
  identity, and external identity. The ResourceHost sample now explicitly runs
  in built-in Identity mode by default while documenting the
  `Authentication:Enabled=false` override for permissive local development.
- Resource action, image update, and replica update activity now default the
  audit actor from the current authenticated Control Plane principal when the
  command omits `TriggeredBy`; authenticated Control Plane requests take
  precedence over client-supplied actor text, while background/system work can
  still use explicit system actors when no authenticated request is present.
- Built-in ASP.NET Core Identity sign-in now has an explicit
  `Authentication:BuiltInIdentity:AllowUserNameSignIn` policy. The default
  remains email-only; enabling the policy allows local usernames for browser
  sign-in, password-token requests, and in-memory identity users.

### 2026-06-18

#### Changed

- The generated Resource Manager Identity tab now shows resource identity
  provisioning status and status diagnostics, including missing
  provisioning-status provider warnings, and refreshes status after invoking
  provisioning.
- Identity provisioning resources now expose a `setupIdentityProvider`
  Resource Manager action that runs provider setup or reconciliation through
  the existing provider-neutral setup hook and requires the identity
  provisioning permission on the provisioning resource.
- Identity provisioning setup actions now report a Resource Manager action
  availability reason when the provisioning resource is not attached to a
  configured resource identity provider.
- Application setting and environment reference displays now distinguish
  unchecked identity grant status from a checked missing grant, so Resource
  Manager does not show a grant-required warning before grant data is loaded.
- Control Plane API ProblemDetails for setting reference resolution failures
  now include `settingName` and `referenceKind` extensions while preserving
  the `resourceActionUnavailable` error code.
- Control Plane image and replica update preflight failures now return stable
  `resourceImageUpdateUnavailable` and `resourceReplicasUpdateUnavailable`
  ProblemDetails codes instead of collapsing provider readiness failures into a
  generic operation failure.
- Denied resource actions now record warning resource activity entries using
  the failed action event type before returning the insufficient-permission
  error.
- Resource event queries now support `spanId` filtering alongside `traceId`
  across the in-process store, persisted store, Control Plane API, remote
  client, and Resource Manager related-activity links.
- Resource detail pages now expose resource logs and traces as inline
  `Telemetry` views when matching signals exist, and trace/log links now keep
  users in the resource detail context.
- Resource Manager now defines a standard `management:monitoring` predefined
  resource view ID and icon metadata so providers can contribute resource
  Monitoring tabs under Management.
- Resource Manager now defines a standard `telemetry:metrics` predefined
  resource view ID and icon metadata so providers can contribute application
  Metrics tabs under Telemetry.
- Telemetry metrics now have in-memory Control Plane storage, list/ingest API
  endpoints, remote-client support, shared and inline Metrics views, and
  Project Reference sample request count/duration ingestion.
- Shell navigation now supports parented navigation items, and Logs, Traces,
  and Metrics now appear as child items under Observability.
- Resource Monitoring now has provider-backed snapshot contracts, Control
  Plane API/client support, a generated Management > Monitoring tab, Docker
  container CPU/memory metrics, and a dedicated proposal tracker.
- Resources that support generated resource monitoring now advertise the
  `monitoring` resource capability, and Resource Manager requires both that
  capability and provider monitoring availability before showing the generated
  Monitoring tab.
- Docker resource monitoring snapshots now include network I/O, block I/O,
  process count, restart count, and uptime metrics when Docker reports them.
- Application resources now provide basic process resource monitoring for
  executable and ASP.NET Core project resources, including CPU, memory, thread
  count, process count, and uptime snapshots while the local process is
  running.
- Single-instance container-backed application resources now expose generated
  resource Monitoring snapshots from container-host stats when a static/default
  container host can be resolved; replica-mode container apps remain on the
  planned provider-owned dashboard path.
- Container app resources now have a provider-owned Management > Monitoring
  tab that summarizes single-instance container metrics and aggregates
  replicated app usage by projected runtime replica/container.
- Projected container app runtime replica resources now advertise the
  `monitoring` resource capability and can return resource monitoring snapshots
  from container-host stats when their owner app and static/default container
  host can be resolved.
- Logs views now show explicit not-found states when URL parameters reference
  unavailable log sources or resource log filters instead of silently falling
  back to another log selection.
- Traces and Metrics views now show explicit not-found states when URL
  parameters reference unavailable telemetry resources or scopes instead of
  falling back to the first available resource.
- Resource detail pages now show an explicit not-found state when the `tab`
  query parameter references an unavailable resource view instead of silently
  falling back to another tab.
- The Add Resource page now shows an explicit not-found state when the `type`
  query parameter references an unavailable resource type instead of silently
  falling back to the first installed type.
- Resource detail Traces and Metrics tabs now compose dedicated resource-tab
  wrappers over shared explorer components, matching the Logs tab treatment
  instead of embedding the route page surfaces directly.
- Generated Resource Manager tabs now use a shared ordered section layout so
  provider extensions can append sections to standard views such as Overview,
  Endpoints, DNS, Identity, Access control, Activity, and Monitoring without
  replacing the entire tab.
- Configuration Store and Secrets Vault now contribute provider-owned summary
  sections to the generated Overview tab instead of replacing the standard
  Overview page.
- Resource detail side navigation now omits duplicated resource metadata and
  leaves canonical identity, group, provider, and declaration details in the
  Overview tab.
- Configuration Store and Secrets Vault resources now provide the same basic
  service-process resource monitoring snapshots through their local service
  process runner.
- The generated Resource Manager Monitoring tab now preserves provider metric
  order so primary usage metrics can appear before supporting counters.
- Configuration Store and Secrets Vault resource detail menus now use the
  generated General Configuration tab instead of duplicate Settings tabs, and
  place Entries and Secrets under General with distinct icon metadata.
- Configuration Store Entries and Secrets Vault Secrets views now use more
  specific section headings, compact counts, icon-led editor actions, and
  responsive row layouts.
- Container app Deployment and Scale and replicas tabs now appear under an
  Application resource menu group, and replica diagnostics are merged into
  Scale and replicas instead of a separate Replicas tab.
- Telemetry trace and metric queries now accept provider-neutral scope filters
  for scope resource ID, scope name, scope kind, and deployment revision so
  future Resource Manager views can filter multi-instance resource signals by
  scope.
- Resource observability metadata now includes provider-neutral telemetry
  source and scope declarations, Control Plane API/client resource projection,
  and shared/inline Trace and Metric scope selectors for resources with
  multiple announced telemetry scopes.
- Load balancer resources now have a Resource Manager Configuration tab for
  adding or editing routes on existing load balancers, and application endpoint
  shortcuts now route to that editor when exactly one same-group load balancer
  is available.
- Provider-selected DNS name mappings now show a Resource Manager
  pending-publish diagnostic before the first reconcile observation, pointing
  users to the DNS zone reconcile action.
- Local host-name publishing observations now project hosts-file target and
  resolver-cache refresh details onto name mappings, and Resource Manager
  shows those as materialization diagnostics after reconcile.
- Local host-name publishing now feeds wildcard-host and unpublishable target
  address checks into DNS zone Reconcile name mappings action availability.
- Name mapping generated diagnostics now warn when the target resource,
  target endpoint, or local host-name target endpoint address is unavailable.
- Container app volume assignment and Scale and replicas surfaces now warn
  when replicas would mount volumes that do not advertise access compatible
  with replica fan-out.
- Volume resources now project storage runtime status for direct local paths
  and storage-owned subpaths so Resource Manager can warn about missing paths
  or invalid subpaths before a consuming resource is started.
- Application Topology now includes a built-in development resource identity
  for the backend API, startup identity provisioning, and scoped grants for
  Configuration Store and Secrets Vault read access.
- Application Topology now also provisions its Configuration Store and Secrets
  Vault resource identities on startup so the identity and access-control demo
  shows provisioned identities on both protected target resources.
- Application overview pages now surface Start readiness using existing
  Resource Manager action availability reasons so preflight blockers are
  visible before invoking lifecycle actions.
- Application Start and Restart action availability now preflights configured
  app setting and environment-variable references through registered
  configuration-entry and secret resolvers, so missing entries or secrets are
  reported before provider dispatch without exposing resolved values.
- Container app Deployment tabs now surface image-update and restart readiness
  diagnostics before enabling the Deploy command.
- Container image and replica updates with automatic restart now run restart
  readiness checks before saving deployment changes when the app is already
  running, so a known restart blocker does not leave the resource partially
  updated.
- Application overview pages now summarize configured app setting and
  environment-variable references, including safe target details and identity
  grant status for configuration and secret references.
- Programmatic resource projections now include declaration persistence
  metadata, and resource details show whether a resource is a startup
  declaration or a persisted declaration.
- Resource Manager detail pages and resource-list blades now warn when a
  resource is a transient startup declaration whose UI changes are not durable.
- Resource Manager inline action buttons now include read-only and
  control-plane action-unavailable reasons in their titles.
- Application overview pages now show configured storage mounts with volume,
  target path, access mode, and runtime materialization status.
- Application overview pages now list inbound network mappings,
  load-balancer routes, and DNS name mappings with target and provider status.
- Application overview pages now summarize resource identity binding,
  provisioning status, and outbound permission grants with a link to the
  Management > Identity tab.
- Resource Manager now includes a generated Management > Access control tab
  for assigning and revoking resource identity grants grouped by target
  resource, with Control Plane API/client commands for grant intent changes.
- The generated Resource Manager Access control tab now treats the current
  resource as the protected target, uses a searchable resource-identity picker,
  and groups assigned access by the resource identity that can access the
  target resource.
- The built-in Identity authentication mode now exposes a rudimentary
  shell Users page for creating local test users with roles and CloudShell
  resource-group, resource, or resource-permission claims.
- The shell Users page now indicates when local users are backed by the
  in-memory identity store so operators know those users are process-scoped.
- The generated Resource Manager Access control tab now filters its permission
  picker to operations relevant to the current target resource while keeping
  custom and all-permission options available.
- Resource Manager now shows generated Identity and Access control tabs when
  the environment has a default resource identity provider. The Identity tab
  reflects identity enablement with an editable `Enable identity` checkbox
  backed by Control Plane registration identity state, and Access control uses
  a Fluent UI autocomplete search box instead of a separate search field plus
  select.
- Access control now projects resource identities as `ResourceIdentity`
  principals, exposes principal metadata on permission-grant API responses,
  and shows assignment controls for protected target resources even when the
  target resource does not have its own identity binding. This follows
  [ADR-20260618-002](ADR.md#adr-20260618-002-model-access-control-as-principal-to-resource-grants).
- Identity providers now have a provider-neutral directory query contract for
  future Entra/AD-style principal lookup across users, groups, service
  principals, managed identities, workload identities, and provider-owned
  identity references.
- Control Plane API/client now expose provider-backed principal lookup through
  `IResourceManager.QueryResourcePrincipalsAsync(...)`; Resource Manager Access
  control uses that principal source for its resource-identity picker, and the
  built-in ASP.NET Core identity provider exposes provisioned resource identity
  clients, persisted local users, and configured in-memory test users through
  the same directory hook for local-development reference behavior.
- Programmatic access grants now use `ResourcePrincipalReference` through
  `resource.Principal` and `Allow(principal, permission)`, keeping resource
  `Identity` focused on identity binding configuration and provisioning.
- The ResourceHost sample now configures the built-in in-memory identity
  provider with an `alice` ASP.NET Core Identity test user, grants that user
  access to the sample database, and verifies that login user can only read the
  granted resource.
- `ConfigureInMemoryIdentity(...)` now uses an in-memory ASP.NET Core Identity
  store for local development, so configured users, roles, claims, and
  grant-derived resource permissions are all cleared on shutdown.
- Programmatic resource declaration startup now names the persisted-declaration
  handoff explicitly and tests that transient declarations are projected
  without creating core resource registration rows.
- Resource Manager-authored DNS name mapping create/update now rejects
  duplicate host/exposure mappings in the same DNS zone before saving.
- Resource Manager DNS name mapping create/update forms now show duplicate
  host/exposure conflicts before submitting.
- The generated Resource Manager Environment tab now uses the
  `management:environment` predefined view ID so it appears under Management
  with other resource concerns.
- Container app Storage now appears under the Application Resource Manager menu
  group, and container app Deployment plus Scale and replicas tabs now carry
  explicit icon metadata.
- Resource Logs now default to an operational `All logs` view instead of
  Activity when application/runtime logs exist, expose an explicit `All
  resources` resource filter for the standalone Logs page, and open log-entry
  details only after selecting an entry so the log feed can use the full width.
  The standalone Logs page and generated resource Logs tab now compose shared
  log explorer/feed/viewer/details components without embedding the route page
  in the resource tab, and the resource tab uses a slimmer log view that omits
  standalone Logs page context.

#### Fixed

- Invalid Resource Manager details URLs now navigate to a dedicated Resource
  not found page that shows the missing resource ID instead of rendering the
  standard resource details layout.
- Application start now resolves service-discovery environment variables from
  the Resource Manager projection instead of resolving scoped resource
  providers from the root service provider.
- Configuration Store and Secrets Vault resource startup now use configurable
  service readiness timeouts with a longer default so sample dependency
  autostart tolerates local child-service startup cost.
- Sample smoke test command failures now include the response body and allow
  longer resource-action requests for dependency startup.
- Detached local process launches now resolve the current `dotnet` host path
  so provider-owned child services and project resources can start when
  non-interactive shells do not have `dotnet` on `PATH`.
- Generated and application-specific Overview pages now show declaration
  persistence again so startup declarations are visible in Resource Manager.

#### Documentation

- System design guidelines now link to the Fluent regular icon catalog for
  shell and Resource Manager icon selection.
- Roadmap and logging-infrastructure planning now call out resource-scoped
  inline Events under Resource Manager Management, plus Logs and Traces under
  a resource-detail Telemetry menu group, while distinguishing application
  Telemetry Events/Metrics from Resource Events/Metrics and placing provider
  process/container resource monitoring under Management.
- Roadmap planning now classifies work as features, backend enhancements, or
  UX enhancements so impact-based ordering can treat UI polish and backend
  capability work independently.
- Resource monitoring planning now calls out provider-owned container app
  Monitoring dashboards for app-level summaries and per-replica/container
  resource metric breakdowns.
- Control Plane API planning now records live telemetry and resource
  monitoring subscriptions for split-hosted UIs as a later design question
  after basic provider monitoring support.
- Telemetry planning now defines stable resource-scoped Logs, Traces, and
  Metrics with an `All instances` scope default for multi-instance resources,
  while keeping provider-observed resource metrics under Management >
  Monitoring.

### 2026-06-17

#### Changed

- Local Storage overview pages now warn when consumers of owned volumes report
  partial, inactive, or unobserved storage mount materialization, using the
  same projected mount materialization attributes shown on application and
  volume views.
- Local Storage resources now project `storage.runtimeStatus` and
  `storage.runtimeStatusReason` for provider-backed filesystem availability,
  and Resource Manager warns when an explicit local storage root is
  unavailable.
- Added `docs/resource-model.md` as the low-level structure reference for the
  projected `Resource` object, covering identity fields, lifecycle state,
  relationships, endpoint descriptors, endpoint network mappings, configured
  endpoint mappings, actions, capabilities, attributes, ownership metadata, and
  resource/service terminology.
- `ResourceEndpoint` no longer carries an address; endpoint factories now
  create endpoint contracts, address-bearing compatibility factories only infer
  target ports, and concrete reachability remains on endpoint-network mappings.
- DNS/name publishing now resolves target addresses from
  `ResourceEndpointNetworkMapping` when available, with `ResourceEndpoint`
  address retained only as a compatibility fallback. The resource endpoint
  factory now supports address-less endpoint contracts.
- Resources now expose endpoint-network mapping lookup helpers so consumers can
  resolve reachable endpoint addresses by endpoint name. Resource health checks
  use those mapped addresses before falling back to legacy endpoint addresses.
- Application service-discovery environment variables now resolve endpoint
  binding addresses from endpoint network mappings before falling back to
  legacy endpoint addresses.
- Application overview endpoint display now resolves projected and DNS-derived
  endpoint addresses through endpoint network mappings before falling back to
  legacy endpoint addresses.
- Load-balancer route resolution now carries target endpoint network mappings
  to providers, and the Traefik provider uses mapped target addresses before
  falling back to legacy endpoint addresses.
- Endpoint mapping provisioning contexts now carry source and target endpoint
  network mappings, and local host networking provisions proxy bindings from
  mapped addresses before falling back to legacy endpoint addresses.
- Container application declaration helpers now accept address-less
  `ResourceEndpoint` contracts with target ports and convert them into service
  ports without requiring a manual host/port mapping.
- Application resources with declared endpoint ports now project address-less
  `ResourceEndpoint` contracts and put concrete local reachability in
  `ResourceEndpointNetworkMapping`.
- Docker runtime container projections now expose published container ports as
  address-less endpoint contracts and project Docker host/container reachability
  through endpoint network mappings.
- Configuration Store and Secrets Vault resources now project service endpoints
  as address-less endpoint contracts with concrete service URLs carried by
  endpoint network mappings.
- Container application declaration now converts address-bearing endpoint
  inputs into endpoint mapping intent instead of keeping the address in the
  legacy application endpoint field.
- Network resources now project network-owned endpoints as address-less
  endpoint contracts and carry host-local resolved addresses in endpoint
  network mappings.
- Service resources now project service ports as address-less endpoint
  contracts and carry host-local resolved service addresses in endpoint network
  mappings.
- Load balancer resources now project entrypoints as address-less endpoint
  contracts and carry host-local entrypoint URLs in endpoint network mappings.
- Static CloudShell and managed sample resource providers now project endpoint
  addresses through endpoint network mappings instead of endpoint contracts.
- Docker host resources now project their `host` endpoint as an address-less
  endpoint contract and carry the configured Docker host URI as an endpoint
  network mapping.
- Legacy application endpoint strings now project as address-less endpoint
  contracts, with the configured application URL carried by an endpoint network
  mapping.
- The sample resource host now projects sample service addresses through
  endpoint network mappings instead of address-bearing endpoint contracts.
- Docker container start availability checks now validate endpoint network
  mappings so occupied published ports are still detected after endpoints
  became address-less contracts.
- Platform endpoint assignment validation now uses only endpoint network
  mappings, removing the obsolete endpoint-address validation path.
- Host-local network resolution now materializes endpoint network mappings
  directly instead of returning address-bearing resource endpoints.
- Application overview endpoint display now uses configured fallback addresses
  directly instead of synthesizing address-bearing resource endpoints.
- Docker container declarations can now create address-less endpoint contracts
  plus endpoint network mappings directly, and the container deployment sample
  uses that mapping-native authoring path for the local registry.
- Endpoint network mappings now have a `ForEndpoint(...)` factory that
  standardizes mapping IDs, target references, and source endpoint names across
  providers and samples.
- `ResourceEndpointNetworkMapping.ForEndpoint(...)` now normalizes whitespace
  on resource IDs, endpoint names, addresses, and optional mapping metadata.
- Endpoint references now have a `ResourceEndpointReference.ForEndpoint(...)`
  factory used by endpoint mapping normalization paths.
- Endpoint network mappings now expose a shared endpoint matching helper used
  by resource lookup, Resource Manager endpoint views, and Docker provider
  validation instead of duplicating target/source/name matching logic.
- Resources now expose a resolved endpoint address helper that prefers
  endpoint network mappings and falls back to legacy endpoint addresses, and
  service discovery, overview, health check, and DNS host publishing paths use
  it consistently.
- Traefik dynamic load-balancer configuration now resolves target endpoint
  addresses through the resource-level endpoint address helper instead of
  reading mapping and legacy endpoint addresses separately.
- Application provider local endpoint availability checks now keep only the
  endpoint-network-mapping path and remove the obsolete endpoint-address
  overload.
- Resource endpoints now expose a shared port-resolution helper that prefers
  `TargetPort` and falls back to legacy endpoint-address parsing; load-balancer
  route resolution uses that helper instead of a Control Plane-local parser.
- Resource endpoints now also expose shared address-string port parsing used
  by built-in CloudShell, application, configuration store, and Secrets Vault
  providers instead of provider-local parsing helpers.
- Endpoint network mappings now expose shared URI and port parsing helpers
  used by Docker endpoint availability checks and Control Plane
  load-balancer/endpoint-assignment resolution.
- Resource endpoints now expose a shared URI parsing helper used by endpoint
  health checks, application provider endpoint setup, and local-host endpoint
  mapping provisioning instead of parsing legacy endpoint addresses directly
  in those paths.
- Endpoint network mappings now require a host-bearing absolute URI when using
  the shared URI parsing helper, and load-balancer backend host resolution uses
  the shared mapping/endpoint URI helpers instead of parsing addresses itself.
- Resources now expose mapping-first resolved endpoint URI helpers, and local
  DNS publishing plus resource health checks use them instead of resolving an
  endpoint address string and parsing it locally.
- Application overview endpoint display now uses the resource-level resolved
  endpoint URI helper when projecting DNS/name-mapped overview addresses.
- Application resource endpoint availability checks now use the shared endpoint
  network mapping URI and port helpers instead of parsing mapping addresses in
  a provider-local helper.
- ASP.NET Core project endpoint normalization now uses the same fixed-endpoint
  to service-port helper as the programmatic registration extensions, removing
  a duplicate provider-local conversion path.
- Resource endpoint and endpoint-network mapping URI parsing now share the
  same host-bearing absolute URI helper.
- Resource endpoint resolution is now mapping-only: `Resource` no longer
  synthesizes endpoint network mappings or resolved endpoint addresses from
  legacy `ResourceEndpoint.Address` values.
- Control Plane API and remote client endpoint projections no longer carry
  endpoint addresses on `ResourceEndpointResponse`; concrete addresses remain
  on endpoint-network mapping projections.
- Application overview endpoint display no longer falls back to legacy
  `ResourceEndpoint.Address` values when projected endpoint mappings are
  missing.
- Docker container builder endpoint contract overloads no longer convert
  legacy `ResourceEndpoint.Address` values into endpoint-network mappings;
  published ports use the mapping-aware endpoint overload.
- Resource model, networking, and application docs now distinguish CloudShell
  resources, the runtime services they provide, the `cloudshell.service`
  resource kind, endpoint network mappings, and configured endpoint mappings
  consistently.
- Predefined Resource Manager tab IDs now use the `ResourceViewId` value object
  with explicit `GroupId`, `Identifier`, and serialized `Value` parts, so
  providers and shell UI use the same hierarchical view vocabulary such as
  `general:overview` and `networking:endpoints`.
- Resource detail routes, generated tab grouping, predefined-view sections, and
  extension registration now treat tab IDs as logical view identities instead
  of free-form strings, with query-string serialization only at navigation
  boundaries.
- Application resources now contribute provider-owned exposure actions to the
  predefined Endpoints tab, giving endpoint-capable applications direct
  Resource Manager entry points for load-balancer routes and DNS/name
  mappings.
- Application exposure actions now deep-link TCP endpoints into the
  load-balancer quick-create flow with `routeKind=tcp`, so SQL Server and
  other TCP-only targets do not default to an HTTP route.
- Contextual Add Resource links now preserve the originating resource-page
  tab through a sanitized `returnUrl`, and registration forms use that return
  path after Cancel or successful creation.
- Resource Manager UI extension guidance now documents the direction for
  predefined views to light up from projected resource shape, capabilities, and
  resource type declarations before provider-owned sections or tabs add
  resource-specific depth.
- Resource Manager predefined view visibility rules now live in a shared helper
  and the resource Identity tab lights up for resources that participate in
  permission grants, even when the resource does not own an identity binding.
- Built-in Resource Manager and provider tab registrations now use
  `ResourcePredefinedViewIds` for predefined Overview, Configuration, Storage,
  and Volumes views instead of repeating ad hoc hierarchical tab IDs.
- Resource Manager detail links now use a shared `ResourceManagerRoutes`
  helper so shell pages and provider-owned views construct escaped resource
  detail, overview, and tab routes consistently.
- Resource Manager view terminology now distinguishes general Resource Views
  from CloudShell-owned Predefined Resource Views, and the public extension
  API now uses `ResourcePredefined*` names for predefined view IDs,
  definitions, sections, and visibility rules.
- Built-in resource tab registrations now use shared `ResourceTabGroupTitles`
  constants for predefined and provider-owned group labels instead of
  repeating presentation strings in each provider.
- Container apps now treat replicas as an explicit scaling mode. Resource
  Manager exposes a dedicated Scaling tab to enable replicas and set the
  desired count, while single-instance apps no longer project a default
  runtime replica child. The Deployment and Replicas tabs now distinguish
  single-instance mode from replicated mode.
  Decision: [ADR-20260617-001](ADR.md#adr-20260617-001).
- The container app Scaling tab now prompts endpoint-bearing replicated apps to
  create a prefilled load-balancer route, reusing the same exposure-link
  behavior as application Overview and Endpoints views.
  Decision: [ADR-20260617-001](ADR.md#adr-20260617-001).
- Resource detail headers now show the resource icon before the resource name,
  while a shared resource status summary component shows lifecycle and health
  status above the canonical resource identity fields instead of repeating the
  same resource identity card. The resource detail rail now also separates the
  identity fields from grouped resource view navigation with a divider.
- Resource view menu items can now display icons. Predefined Resource Manager
  views provide default icon metadata, and provider-owned tabs can opt into
  custom icons through the resource tab contribution API.
- Internal shell navigation now resets the main view scroll position after
  route changes, including query-driven resource view switches.
- Networking and application resource docs now define ingress as a
  provider/runtime-owned exposure path for resource endpoints, keeping
  application resources as endpoint owners while reserving load balancers for
  explicit user-managed routing surfaces.
- Application endpoint helper methods now project explicit assignment metadata:
  fixed endpoint URIs and fixed helper ports become manual local endpoint
  assignments, while helper calls without a fixed port become explicit
  auto-assigned endpoint intents.
- Resource type contributions can now declare endpoint descriptors, and the
  built-in ASP.NET Core project, container app, and SQL Server resource types
  advertise their default resource endpoint names, protocols, and target ports.
- Endpoint descriptors now indicate whether a resource type supports port
  remapping, and application registration flows use descriptor metadata for
  default endpoint names, protocols, and target ports instead of duplicating
  those defaults in each create form.
- Networking docs now clarify that port remapping does not bypass topology:
  the remapped concrete endpoint still belongs to a local, container-host,
  virtual-network, or public exposure path that endpoint mappings materialize.
- Networking and domain-model docs now use the same endpoint vocabulary:
  endpoint descriptors, endpoint requests, resolved endpoints, endpoint
  network mappings, and configured endpoint mappings. They also clarify that
  `network:host` is the default topology boundary while
  `cloudshell.hostNetworking.local:host-local` is the provider resource that materializes
  host-local behavior.
- The CloudShell goal and networking docs now state the platform principle of
  exposing provider behavior through familiar, standardized concepts that
  transfer across use cases and systems, while keeping provider-specific
  implementation details inspectable when useful.
- Networking docs now distinguish endpoint mappings from topology-resolved
  addresses and environment policy, including the implied local network used
  by local development and the direction that managed
  on-premise environments can require tenant virtual networks and gate
  localhost, public exposure, and DNS/host-file changes by permission.
- The Resource Manager Endpoints tab now separates endpoint mapping, current
  topology-resolved address, and topology/exposure context so users can
  distinguish what a resource exposes from how it is currently reachable.
- Resource Manager networking views now present resource endpoints as
  protocol/target-port contracts and move copy/open actions to mapped
  addresses, including provider-owned application exposure actions.
- ASP.NET Core project create and update views now use endpoint assignment
  with an optional fixed local port instead of asking users to enter a raw
  endpoint URI under resource-specific configuration.
- ASP.NET Core project endpoint assignment UI and documentation now describe
  fixed local ports as a local-development mapping convenience, while private
  IPs, internal DNS names, and public exposure remain Networking concerns.
- ASP.NET Core project startup now prefers projected endpoint-network mapping
  addresses when setting `ASPNETCORE_URLS`, falling back to the provider's
  local mapping calculation only when no Resource Manager projection is
  available.
- Networking docs now clarify that application resource endpoints are
  resource-owned port contracts, while virtual-network addresses and private
  DNS names are endpoint/network and name mappings over those ports.
- Endpoint assignment UI can now show network selection and optional manual
  host/address fields. ASP.NET project, container app, and SQL Server create
  flows persist the selected network and manual endpoint metadata on their
  service ports, and ASP.NET project edit flows preserve those values.
- Projected resource endpoints now carry optional target-port metadata, so
  application endpoints can expose the resource-owned port while topology,
  network, exposure, and DNS mappings remain separate primitives.
- Resources now project endpoint-network mappings through the Control Plane API
  and remote client so local/Aspire-like endpoint helpers can expose mapping
  addresses separately from the resource endpoint contract.
- Programmatic resource documentation now treats Aspire-compatible endpoint
  helpers as producing endpoint mappings to the implied local network, not as
  the canonical networking model.

### 2026-06-16

#### Changed

- Resource inventory rows, Resource Manager detail blades, resource detail
  cards, and Docker container lists now use Fluent resource icons instead of
  initial-letter badges for resource and sub-resource identity.
- Resource Manager settings summary cards and custom shell view summary cards
  now use Fluent icons instead of initial-letter badges.
- Resource-like lists in observability, generated resource overviews, DNS
  zones, storage volumes, volume consumers, and container app replicas now show
  consistent Fluent resource icons.
- Resource action buttons and action menus now render lifecycle, logs,
  details, and overflow affordances with Fluent icons instead of CSS-drawn
  glyphs.
- Resource Manager primary actions now use Fluent button icon slots for
  create, add-volume, import/export, and apply commands where the icon
  clarifies the command behavior.
- Resource Manager identity views now show scoped resource Name between
  Resource ID and optional display name, so users can distinguish the canonical
  platform identity from the authored resource name.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Built-in programmatic resource declarations now default projected labels back
  to the scoped resource name when `.WithDisplayName(...)` is not set, instead
  of auto-humanizing resource IDs into implicit display names.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Trace and structured-log detail actions now render direct links for related
  logs, related activity, traces, and resource details, so Fluent UI navigation
  controls remain reliable even when the server circuit is refreshing data.
- Fluent UI navigation actions now use `FluentAnchor` instead of
  `FluentButton Href`, and agent/system guidance links to the Fluent UI Blazor
  documentation for component behavior.
- Trace span detail headers now align the service color indicator with the
  selected span title.
- Shell navigation now renders aligned Fluent UI icons for built-in views
  instead of initial-letter badges.
- Collapsed shell navigation state is now loaded by `MainLayout`, which
  renders `nav-collapsed` directly on the shell element while `NavMenu`
  handles the toggle interaction.
- Shell navigation now uses Fluent UI's `FluentNavMenu` and `FluentNavLink`
  components while preserving CloudShell's grouped menu styling and
  layout-owned collapsed state.
- The shell topbar is now separated from layout state handling so navigation
  persistence, shell chrome, and command-surface UI are easier to evolve
  independently.
- The Add Resource page now uses a compact single-column registration flow
  with a dedicated resource-type header panel and a constrained form surface,
  avoiding horizontal clipping and type-picker overlap across shell sizes.
  The constrained create flow now centers within the shell content area and
  no longer repeats the selected resource type title/description above the
  registration form fields.
- The Add Resource page now uses a custom resource-type picker with compact
  selected labels, rich description rows, and Fluent UI icons for built-in
  resource types instead of initial-letter badges. The Extensions page now
  shows the same resource-type icon mapping.
- Resource detail pages now expose the same capability-gated delete
  confirmation flow as the Resource Manager inventory blade.
- Resource status indicators now show a compact Fluent progress indicator for
  starting, stopping, pausing, and restarting transitions in Resource Manager
  views.
- Resource state now includes an explicit `Stopping` transition, and
  application resources persist that transient state while stop procedures are
  in progress.
- In-process resource action procedures now emit Resource Manager change
  notifications when lifecycle actions start and when they complete, including
  dependency auto-start actions.
- In-process resource action procedures now emit failed action change
  notifications when lifecycle actions fail, including the requested resource
  when its start is blocked because a dependency could not start.
- Resource Manager orchestration settings now expose configurable dependency
  start-failure behavior through appsettings and the Orchestrator settings UI:
  fail the requested action or warn and continue.
- Dependency auto-start now walks transitive dependencies even when an
  intermediate dependency is already running, so missing backing dependencies
  still block or warn the requested action according to orchestrator settings.
- Container-backed application resources now treat immediate container-host
  process exits as start failures, including Docker daemon errors, instead of
  recording a successful start that later projects as stopped.
- Application resources now register separate provider boundaries for
  executable apps, ASP.NET Core projects, container apps, and SQL Server while
  sharing internal application infrastructure inside the applications
  capability package. SQL Server still runs through the container application
  infrastructure today, but now has a provider boundary that can evolve toward
  a managed SQL Server resource type.
- Resource Manager pages now use action-start/action-complete notifications to
  show lifecycle transition indicators for dependency auto-starts and other
  externally triggered in-process resource actions.
- Resource Manager now renders lifecycle transition indicators immediately
  when action-start notifications arrive, before the resource model refresh
  completes.
- Application resource overviews now render dependencies as navigable resource
  links with resolved names and resource types instead of comma-separated raw
  identifiers.
- Application resource overviews now include app-scoped diagnostics links for
  activity, logs, and traces when those resource signals are available.
- Application resource overviews now show add-route and add-name-mapping entry
  points for any application resource with an addressable endpoint, not only
  container-backed applications.
- Resource details now add a shared Networking tab for resources with
  endpoints, networking capabilities, endpoint mappings, load-balancer routes,
  or network resource shape, so endpoint and exposure inspection can move
  into a standard concern view.
- Resource details now split networking concerns into separate Endpoints and
  DNS tabs under the Networking group. Those views provide non-running,
  read-only-aware entry points for endpoint configuration and name-mapping
  creation while overview remains the summary surface. Overview and the
  resource-specific Configuration tab now sit under the General tab group.
- Generated resource overviews now focus on essential identity, runtime,
  diagnostics, relationship, and observability summaries instead of repeating
  detailed endpoint, DNS, load-balancer, attribute, action, and health-check
  lists owned by specific tabs or command surfaces.
- Resource detail tab grouping now normalizes contributed `Overview` and
  `Configuration` groups into `General`, so provider-owned resource tabs match
  the generated resource detail grouping. Normalized groups are aggregated even
  when tab ordering places other groups between contributed tabs.
- Application resource overviews now summarize essentials, container-host
  status, networking, storage, environment, and diagnostics while linking to
  dedicated tabs for endpoint, DNS, storage, and environment details.
- Application resource overviews now display the best available endpoint:
  inbound DNS/name mappings first, then projected resource endpoints, then the
  definition endpoint fallback, so container apps with endpoint ports expose an
  address on the Overview tab.
- Resource Manager UI extensions can now contribute provider-owned sections to
  predefined resource views such as Endpoints and DNS without replacing the
  whole tab. Predefined view IDs are exposed through `ResourcePredefinedViewIds`
  so providers and shell components use the same tab/view vocabulary.
- Predefined resource views now have an explicit extension contract in
  `ResourcePredefinedViews`. The extension builder validates whether a built-in
  view can be replaced by a provider-owned tab and whether it accepts
  provider-owned sections, rejecting unknown or non-extensible predefined-view
  targets during extension registration.
- Local UI-host and Control Plane user-settings providers now serialize access
  to `Data/environment-settings.json` through a shared in-process gate and
  atomic file replacement, preventing shell circuit failures during reloads or
  reconnects when navigation or display preferences are persisted.
- Log and trace source filters now use native select controls in the
  observability views, avoiding Fluent UI popup state during source changes and
  periodic trace refreshes.
- Resource inventory blades now show the generated Details action for
  resources with custom detail routes when the user has read access, instead
  of requiring manage access for an inspection-only navigation path.
- Resource Manager permission boundaries can now combine global and
  resource-scoped permissions, and the Storage volumes tab uses that shared
  boundary for the Add volume action.
- Resource Manager create forms no longer expose display-name editing. UI
  registrations use the resource name as the canonical create command name,
  leaving display names as programmatic/local-development presentation labels.
- Resource registration components no longer receive display-name cascading
  state or display-name field parameters now that Resource Manager create flows
  only ask for resource names.
- SQL Server now projects as a managed service resource instead of a container
  app class, and SQL Server guidance now treats arbitrary image override as a
  temporary sample/container bridge rather than the future managed service API.
  Decision: [ADR-20260615-003](ADR.md#adr-20260615-003).
- Projected resources now carry explicit `DisplayName` separately from the
  scoped `Name`, and the Control Plane API/client maps that field so Resource
  Manager labels can stay friendly while details, logs, and automation keep
  canonical resource names.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).

### 2026-06-15

#### Added

- Added a portable local host networking provider resource, endpoint-mapping
  provisioner contract, Resource Manager UI readiness/provider display, and a
  Host Virtual Network sample.
- Added a Managed SQL Server resource proposal and updated the SQL Server
  resource documentation to clarify that the current container-backed
  implementation is transitional. Future SQL Server UX should be
  database-oriented and should not expose generic container app deployment
  controls by default.
  Decision: [ADR-20260615-003](ADR.md#adr-20260615-003).

#### Changed

- Identity providers that name a provisioning resource now declare that
  resource boundary automatically, and the Control Plane projects
  `identity.provisioning` declarations as stateless infrastructure resources
  for permission checks, setup hooks, and provisioning-status reads.
- Protected-service resource-permission evaluation now accepts both direct
  `cloudshell.resource-permission` claims and nested Keycloak-style
  `cloudshell.resource-permission` JSON claim output.
- The Third-party Identity sample now has automated Docker Compose smoke
  coverage for the Keycloak-provisioned workload path: the test starts
  Keycloak, verifies the provisioning resource boundary and provisioning
  status, starts dependent resources, and confirms the API reads Configuration
  Store with a Keycloak-issued token.
- ApplicationTopology now declares Configuration Store and Secrets Vault
  resources and injects referenced setting/secret values into the backend API,
  with the frontend `/upstream` response including a redacted settings check.
- ApplicationTopology now declares a local-hostname DNS zone and maps
  `app.application-topology.cloudshell.local` to the frontend endpoint so the
  broad MVP sample covers name-mapping projection as part of the app exposure
  path.
- ApplicationTopology now disables startup autostart for its SQL Server, API,
  and frontend resources so the documented manual startup order avoids
  concurrent project builds against the shared ServiceDefaults project.
- Volume overview pages now show reverse storage consumers with declared mount
  target path and read/write mode when the consuming workload descriptor is
  available, while preserving the dependency fallback used for deletion safety.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Container hosts now have a standard `storage.mount.filesystem` capability.
  Docker-backed hosts advertise it, configured default hosts inherit it, and
  application Start/Restart availability reports when a selected host cannot
  mount a managed `FileSystem` volume.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- The local Docker runner now records runtime-observed volume mount
  materialization facts after successful container app starts. Application
  overview pages show mount source, access, and active/not-active status, and
  projected application resources expose aggregate materialization attributes
  that volume overviews can display for consumers.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- ApplicationTopology smoke coverage now asserts the SQL Server resource
  projects declared-but-not-active volume mount materialization attributes
  before the workload is started, keeping the broad MVP sample aligned with
  the storage diagnostics path.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Declared Docker container resources now participate in resource action
  availability checks for Start actions and report occupied local TCP/HTTP
  endpoint ports before Docker is asked to start the container. This covers
  local registry resources such as the Container App Deployment sample.
- The Container App Deployment sample now reads
  `ContainerAppDeployment:RegistryPort`, its smoke test runs the sample with an
  allocated registry port, and the local registry helper script accepts
  `CONTAINER_APP_DEPLOYMENT_REGISTRY_PORT` so local registry tests can avoid
  host port conflicts.
- The Container App Deployment deploy helper now also derives its default
  `SAMPLE_REGISTRY` value from `CONTAINER_APP_DEPLOYMENT_REGISTRY_PORT`, so
  the registry creation and mock deployment scripts use the same port
  convention.
- The Container App Deployment README now clarifies that the declared local
  registry resource models and tracks the registry in CloudShell, while
  `create-registry.sh` still materializes the Docker registry container for
  local runs.
- Added the shared `IResourceVolumeMountMaterializationStore` contract for
  runtime-observed volume mount facts. The application runtime state store now
  implements it, and Docker Compose records materialized/not-active mount
  observations through that contract after successful lifecycle actions.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Resource Manager generated diagnostics now warn when standard storage mount
  materialization attributes report partial, not-active, or unknown status, so
  volume consumers surface runtime storage attachment issues outside
  provider-specific tabs.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Storage-owned volumes are now hidden from the normal resource inventory by
  default and managed from the parent Storage resource's Volumes tab. Direct
  standalone volumes remain normal inventory resources for local development
  scenarios, while the storage proposal now records that shared on-premise
  environments should be able to restrict host-affecting operations to
  administrators or platform operators.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Creating a volume under a Storage resource now requires manage permission on
  that parent Storage resource. Resource Manager uses the same rule for the
  Storage Volumes tab and volume create form, and the Control Plane enforces it
  before dispatching the create request to the provider.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- The Storage Volumes tab now keeps owned volumes inspectable while showing the
  explicit Manage action only for volumes the current user can manage.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Volume creation now defaults an owned volume to the selected parent Storage
  resource's group when the volume is created from the Storage Volumes tab or
  when a Storage resource is selected manually.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Resource Manager UI now shares helper logic for building resource-to-group
  lookups and checking group-aware resource access. A new resource permission
  boundary component keeps permission-gated UI actions from repeating the
  same authorization and presentation plumbing across management views.
- Resource Manager permission coverage now exercises user-account
  `cloudshell.resource-permission` claims through operation capabilities,
  lifecycle action execution, storage-owned volume creation, and resource
  identity provisioning so the UI-first identity path is covered by the same
  Control Plane service behavior.
- Remote Control Plane authentication coverage now includes a constrained
  bearer credential with resource-scoped read and lifecycle-action claims,
  proving protected API/client calls can inspect resource capabilities and
  execute permitted lifecycle actions without manage/delete permission.
- Resource Manager visibility now treats resource-scoped `resources.manage`
  grants as sufficient to inspect the managed resource and load operation
  capabilities, without broadening data-plane permissions such as secrets or
  configuration value access.
- Remote Control Plane authentication coverage now creates an ASP.NET
  Identity user with a resource-scoped permission claim, obtains a password
  grant token from the built-in authority, and verifies the protected API can
  inspect the managed resource with that user account.
- Applying an existing DNS name-mapping resource in Resource Manager now
  reconciles the parent DNS zone when it exposes the name-mapping reconcile
  action, so local host-name mappings attempt to update the configured hosts
  file from the same UI Apply flow.
- Provider procedure contexts can now emit provider-scoped activity events.
  The application provider records non-secret start/stop process and container
  steps, while DNS name-mapping reconcile records when DNS settings are being
  published and when they have been applied.
- Provider-scoped activity event semantics are now documented in the logging
  infrastructure, domain model, artifact guidelines, and lifecycle
  orchestration proposal. Provider events are resource-scoped procedure
  milestones under `event.provider.<provider-id>.*` and must not include
  secrets or raw credential/configuration values.
- Resource detail Apply failures now stay on the page as an apply error
  message instead of escaping through the Blazor circuit. This keeps local DNS
  permission failures, such as denied writes to `/etc/hosts`, visible without
  breaking the Resource Manager session.
- Resource Manager now makes Resource ID the first identity detail in the
  resource blade, detail sidebar, and generated Overview tab. The UI also
  supports `ResourceManager:EnableDisplayNames` and a Resource Manager
  settings toggle so hosts and users can choose whether display labels or
  canonical resource IDs are primary in Resource Manager.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Programmatic resource declaration APIs now take scoped resource names and
  domain-specific parameters instead of display-name arguments. Providers
  derive canonical resource IDs from those names, and optional labels are
  applied with `.WithDisplayName(...)`.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Added a `ResourceId` value object for typed resource-ID construction and
  validation at normalization boundaries.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Resource Manager create forms now show Name before display name.
  Display name is optional and hidden when display-name presentation is
  disabled, with create flows deriving the canonical resource ID from the
  provided name.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Programmatic resource groups can now be declared with stable IDs. The
  ApplicationTopology sample declares `group:application-topology`, assigns
  its resources to that group, and uses concise display names instead of an
  `Application Topology` display-name prefix.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Added naming-convention guidance for resource IDs, scoped resource names,
  configuration keys, and secret names, including using `--` where a hierarchy
  should map cleanly to JSON configuration or systems where `:` has special
  meaning.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Configuration Store and Secrets Vault `IConfiguration` clients now both map
  `--` to `:` when loading values, so a stored name such as
  `Orders--Api--BaseUrl` is addressable through
  `Configuration["Orders:Api:BaseUrl"]`. The built-in Configuration Store now
  applies broad App Configuration-style key validation, while Secrets Vault
  applies Key Vault-style secret-name validation.
  Decision: [ADR-20260615-004](ADR.md#adr-20260615-004).
- Resource detail pages now use Resource Manager operation capabilities for
  apply-button visibility and apply execution guards, keeping update affordance
  checks aligned with inventory manage/delete/action checks.
- Docker host overview and container tabs now read host/container state,
  container logs, operation capabilities, and container action execution
  through public Resource Manager and log manager APIs instead of internal
  provider stores, keeping provider UI aligned with split-hosting and
  authorization boundaries.
- Resource detail pages now cascade the Resource Manager read-only state to
  provider-contributed tabs. The Docker Containers tab consumes that state so
  container action buttons and execution guards honor read-only mode without
  depending on host UI options directly.
- Added a shared Resource Manager cascading parameter name for read-only
  state so provider-contributed UI can opt into host read-only behavior
  without repeating string literals or depending on the Hosting assembly.
- Docker host configuration now consumes the shared Resource Manager
  read-only cascade, disabling editable fields and guarding apply execution
  when Resource Manager is read-only.
- Configuration Store and Secrets Vault edit tabs now consume the shared
  Resource Manager read-only cascade, disabling metadata, entry, and secret
  editors and guarding apply execution in read-only mode.
- Application configuration and Storage tabs now consume the shared Resource
  Manager read-only cascade, disabling editable workload fields, dependency
  selectors, and volume-mount controls while guarding apply execution.
- Resource Manager read-only UI messages and read-only procedure results are
  now centralized in a shared helper so provider tabs do not repeat the same
  string and result construction.
- Added a reusable `ResourceEditorSection` component for Resource Manager
  editor sections with standard header/action layout, and applied it to
  configuration, secrets, and application storage edit tabs.
- Resource environment variable editing now uses the shared editor section
  component for app settings and environment variable sections, reducing
  repeated Resource Manager section/header markup.
- Service, DNS zone, and load balancer registration pages now reuse the shared
  Resource Manager editor section component for grouped form sections.
- Application, ASP.NET Core project, container image, and SQL Server
  registration pages now reuse the shared Resource Manager editor section
  component for references, dependencies, environment variables, volume mounts,
  and storage sections.
- Configuration Store and Secrets Vault registration pages, plus the
  application update tab, now use the shared Resource Manager editor section
  component for entry, secret, dependency, and network exposure sections.
- Application registration pages now share a raw environment variable editor
  component and input model instead of duplicating add/remove row handling
  across executable, ASP.NET Core project, and container image forms.
- Configuration Store and Secrets Vault create/edit pages now share entry and
  secret editor components with shared input models, including the existing
  masked-secret edit behavior.
- Container image registration and the application Storage tab now share a
  volume mount editor component and input model, preserving disabled-state and
  resource-specific target path placeholder behavior.
- Resource Manager now has a shared resource-selection section component for
  checkbox-based target, network, reference, and dependency selectors, reducing
  repeated selection UI and toggle logic across registration and update pages.
- Added a shared Resource Manager resource-group selector component and applied
  it to Service, DNS Zone, and Load Balancer registration forms.
- Application, ASP.NET Core project, container image, and SQL Server
  registration forms now use the shared Resource Manager resource-group
  selector component.
- Configuration Store and Secrets Vault create/update forms now use the shared
  Resource Manager resource-group selector component, including read-only
  disabling on update tabs.
- Network, Storage, Volume, Docker host, and application update forms now use
  the shared Resource Manager resource-group selector component.
- Added a shared enum select component and applied it to application lifetime
  selectors across application registration and update forms.
- Volume create/update forms now use the shared enum select component for
  access mode selection while preserving custom display labels and locked
  update behavior.
- Core networking, service, DNS, and name-mapping forms now use the shared enum
  select component for protocol and exposure selections.
- Added a shared primary form action component and applied it to matching
  single-action registration forms across Resource Manager, application, and
  configuration pages.
- Resource Manager template export, Resource Manager settings, and application
  deployment submit flows now use the shared primary form action component.
- Added a shared empty-state component and applied it to configuration and
  storage-related resource views with matching unavailable-resource messages.
- Application overview, update, deployment, storage, and replicas views now use
  the shared empty-state component for matching unavailable and unsupported
  resource states.
- Resource Manager update, storage volume, environment, and activity views now
  use the shared empty-state component for matching unavailable and empty
  states.
- Resource Manager resource tabs can now declare named groups. The resource
  detail sidebar renders those group labels instead of relying on divider-like
  padding for Identity and Activity.
- ApplicationTopology is now included in sample smoke coverage. The sample
  host can configure its SQL Server local port, and the smoke guard verifies
  SQL Server, Local Storage, storage-owned volume, project dependencies, and
  grouped resource tabs.
- Host-provided virtual networking now has a portable local host networking
  provider. `cloudshell.hostNetworking.local:host-local` is an activated resource on macOS, Linux,
  and Windows that can materialize virtual endpoint mappings as local TCP
  proxies for HTTP, HTTPS, and TCP endpoints. This is the MVP baseline for
  cross-platform development and team-owned hosts; OS-native Linux, Windows,
  macOS, and runtime-specific providers should plug in through the same
  capability/diagnostic boundary rather than becoming Resource Manager special
  cases. The older `networking:host-macos` helper remains as a macOS-specific
  alias while samples move to the portable provider.
  Decision: [ADR-20260609-002](ADR.md#adr-20260609-002).
- The local host-networking provider now uses the standard
  `network.provisionedMappings` attribute for its active local proxy count, and
  Resource Manager generated networking details display that count when
  available.
- The local host-networking provider now has direct Control Plane test coverage
  that provisions a real localhost endpoint mapping and verifies TCP traffic is
  forwarded through the local proxy.
- DNS/name-mapping reconciliation now records the provider's last runtime
  observation. Name mappings affected by a reconcile action project
  `Published` or `PublishFailed` materialization status, and generated
  Resource Manager diagnostics warn when publishing failed.
- Existing DNS name mappings can now be edited from Resource Manager. The
  update flow preserves the parent DNS zone, uses the existing mapping ID, and
  keeps the parent zone's registration group stable when the child mapping is
  upserted.
- DNS zone detail pages now have a focused overview that lists owned name
  mappings with their target, exposure, provider, and materialization status.
  DNS/name-mapping create and update forms now use CloudShell alert boxes for
  local suffix and local host-name publisher notices instead of unframed
  message bar content.
- Application and generated resource overviews now include DNS/name-mapping
  materialization status when showing inbound DNS-style names, so users can see
  whether a name is logical-only, provider-selected, published, or failed from
  the target resource page.
- Application overview pages now show Aspire-compatible developer service
  discovery references, projected aliases, and representative `services__...`
  environment variable bindings so developers can inspect how referenced
  endpoints will resolve in the local/programmatic flow. The provider and UI
  now share the same display helper for alias and endpoint-key normalization.
- Local Storage overview pages now list owned volumes with consumer counts and
  consumer-reported mount materialization summaries, making storage usage
  inspectable from the storage boundary as well as from individual volumes.
- Container-backed application configuration pages can now change the selected
  container host or return to the default host path, using the same host
  discovery and validation rules as the create flow.
  Decision: [ADR-20260614-002](ADR.md#adr-20260614-002).
- Application overview pages now resolve container-backed resource placement to
  the selected or default container host and show host status, kind, endpoint,
  registry, credentials availability, and advertised capabilities.
  Decision: [ADR-20260614-002](ADR.md#adr-20260614-002).
- Container-backed application overview pages now expose an app-centric
  "Add name mapping" action. The name-mapping registration form can be
  deep-linked with a target resource and endpoint, and it derives a default
  host name from the selected target and DNS zone.
  Decision: [ADR-20260614-002](ADR.md#adr-20260614-002).
- Container-backed application overview pages now expose an app-centric
  "Add load-balancer route" action. The load-balancer registration form can be
  deep-linked with a target resource and endpoint, selects the target resource
  group when needed, and uses the target as the initial route destination.
  Decision: [ADR-20260614-002](ADR.md#adr-20260614-002).
- Resources now project source, management mode, visibility, owner resource,
  and cleanup behavior metadata. The Control Plane API and remote client
  preserve those fields, and Resource Manager hides non-normal resources from
  the standard inventory while keeping them available for parent/detail
  inspection. This prepares container apps to own hidden runtime-managed
  replica/container artifacts.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Added internal orchestrator deployment and revision data contracts so
  container apps, providers, and orchestrators can correlate a stable app
  resource with applied runtime workload versions before rollout history and
  public deployment management APIs are introduced.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Container apps now project requested replica/container runtime artifacts as
  hidden runtime-managed child resources. The child resources are parented to
  and owned by the stable container app, carry replica ordinal/count,
  container-name, revision, and materialization metadata, and stay out of the
  normal Resource Manager inventory. Resource Manager now resolves inventory
  visibility from appsettings defaults and per-user settings: hidden resources
  and hidden runtime-managed artifacts are separate opt-ins, runtime-managed
  inspection requires permission, and non-normal resources remain view-only.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Docker host raw container discoveries are now projected as hidden
  runtime-managed observations instead of normal global inventory resources.
  Explicit `AddDockerContainer(...)` declarations remain normal user-managed
  Docker container resources, and generated child-resource sections now honor
  the same visibility gates as the Resource Manager inventory so provider or
  runtime artifacts do not appear as sub-resources by default.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Container app resources now have a read-only Replicas tab that lists the
  app-owned projected runtime replicas with state, revision, container name,
  materialization, and host metadata. The tab is scoped to the app and does
  not require enabling global hidden or runtime-managed resource inventory
  settings.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Container app image deployment moved from the generic Overview surface into a
  provider-owned Deployment tab. The tab shows the current image, revision, and
  requested replica count, and keeps the deploy-image operation grouped with
  deployment-specific state.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Container apps now project an internal orchestrator deployment view onto the
  stable app resource. The projection includes deployment id, service id,
  status, revision/workload version, requested replicas, and projected runtime
  replicas, and the Deployment tab renders that state without exposing public
  rollout-history or restore APIs yet.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Container app runtime replica child resources now carry the deployment id,
  service id, and deployment revision they implement. The Replicas tab shows
  the app deployment and service identifiers so expected runtime artifacts can
  be correlated with the Deployment tab projection.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Docker host resources now keep host overview and projected container
  inspection separate. The overview summarizes host status and projected
  container count, while the host-scoped Containers tab lists raw Docker
  container observations and their actions/logs without making those runtime
  observations normal global inventory items.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).

#### Samples

- Updated the Load Balancer smoke test to match the sample's current
  `cloudshell.local` DNS zone, local host-name publisher materialization
  status, and generated Traefik host rules.
- The broad MVP application-topology sample is now forked from
  `samples/ProjectReference` into `samples/ApplicationTopology`. Keep
  ProjectReference focused on the small ASP.NET Core project dependency,
  service discovery, logs, and trace baseline; evolve ApplicationTopology into
  the full frontend/backend sample that composes SQL Server with mounted
  storage, configuration, secrets, identity, structured logs, traces,
  container apps, and networking as those primitives stabilize. The first
  ApplicationTopology composition slice now declares Local Storage, a
  storage-owned SQL data volume, and a sample-local SQL Server resource;
  the backend API references SQL Server through CloudShell service discovery,
  exposes a `/database` check endpoint, and the frontend calls that endpoint
  through the API so the sample exercises frontend-to-API and API-to-SQL
  dependencies. Identity-backed SQL/database authentication is explicitly
  deferred; the intended later goal is for the API to use its CloudShell
  resource identity to access SQL Server in an Azure-like flow.

#### Documentation

- Clarified that orchestrator deployments can be default deployments derived
  from ordinary resource state or configuration changes. Resources remain
  individually manageable by Resource Manager while orchestrators use
  deployments/revisions internally to track what was applied.
  Decision: [ADR-20260615-002](ADR.md#adr-20260615-002).
- Updated the development workflow, agent guide, and repo-local skills to
  distinguish implementation slices from pure documentation slices. Agent-made
  documentation-only changes are now review-first and are not committed or
  pushed automatically unless explicitly approved, and contributors must stage
  only files owned by the current chat or thread.
- Added a resource graph import and code generation proposal. The proposal
  treats Docker Compose YAML as the first external input dialect, keeps
  CloudShell graph drafts as the translation boundary, and makes generated C#
  programmatic declarations the preferred first output while also considering
  UI apply, API, and resource-template scenarios.
- Added `CONTRIBUTIONS.md` to codify the shared CloudShell development workflow:
  make focused slices, add tests when behavior changes, run verification,
  update docs/changelog/ADR where applicable, then commit and push each slice.
  The README, agent guide, and repo-local skills now point to that workflow
  instead of duplicating the general procedure.
- Added `docs/goal.md` as the concise product-goal document for CloudShell and
  made the repo-local skills read it before product or stabilization work.
  `docs/roadmap.md` remains the milestone and task-order document,
  `ADR.md` records durable decisions, and this changelog records landed
  changes. The roadmap now also states that the projected focus order can be
  re-evaluated during implementation when another slice better serves the
  immediate MVP goal.
  Decision: [ADR-20260615-001](ADR.md#adr-20260615-001).

### 2026-06-14

#### Added

- The first mountable-volume domain slices are in place: `resources.AddVolume(...)`
  declares a `cloudshell.volume` resource for a local or addressable storage
  allocation, and container apps can declare `WithVolume(...)` mounts that
  reference either that managed volume resource or an unmanaged local volume
  reference. Application resources project a mount count and storage volume
  consumer capability, volume resources project storage capability and safe
  allocation attributes, and workload descriptors carry each mount plus its
  derived read/write mount permission for runtime providers to materialize and
  enforce. Resource Manager now has the first volume selector UI for container
  app create flows, a dedicated Storage tab for container-backed resources
  that can map volumes, and a basic Resource Manager create/configuration/
  overview flow for direct `cloudshell.volume` resources. Storage mappings
  cannot be changed while the target resource is running, and volume deletion
  is blocked while another resource depends on the volume. SQL Server now
  documents and surfaces its known `/var/opt/mssql` data mount point with a
  persistence warning when no data volume is configured. `cloudshell.storage`
  now provides the first Local Storage resource kind using
  `ResourceClass.Storage`: the resource class defines portable storage
  expectations, the Local Storage kind/provider announces and honors the
  `FileSystem` medium, and storage-owned volumes are modeled as sub-items of
  the provider-managed storage root. Direct
  `resources.AddVolume(...)` volumes remain the lightweight exception: they use
  their own supplied relative or absolute path and are not affected by a
  storage resource location. Other providers may expose different sub-item
  semantics until storage capabilities are formalized. The application
  provider now preflights managed volume mounts during Start/Restart action
  availability and reports an unavailable reason when a referenced volume or
  storage parent uses a storage medium the current container materializers do
  not support.
  The default local Docker runner and Docker Compose generator now materialize
  `FileSystem` volume mounts: managed `cloudshell.volume` resources resolve to
  host bind-mount paths, and unmanaged references remain Docker/Compose named
  volumes. Resource Manager volume selectors now distinguish mountable volume
  resources from storage-provider resources and show the volume storage medium
  in application storage flows, so a Local Storage parent is not presented as a
  directly mountable volume. Application overview pages now show attached
  storage mounts so users can inspect source volumes, target paths, and access
  mode from the managed service page while using the Storage tab for edits.
  Provider-backed volume resources, host-specific compatibility negotiation,
  richer materialization diagnostics, broader UI management, runtime
  enforcement, and usage monitoring APIs remain next storage work. The
  Container Host sample now demonstrates the intended storage graph by
  declaring a Local Storage resource, a SQL Server data volume owned by that
  storage resource, and a SQL Server container mount at `/var/opt/mssql`.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- Load balancers now expose lifecycle state only when a runtime provider can
  manage provider-owned infrastructure. File-config/logical load balancers keep
  their apply action but omit `State` rather than pretending to be `Running`.
  This keeps the stable user-facing resource distinct from future provider-owned
  runtime resources that may be inspectable but hidden from normal views.
  Decision: [ADR-20260613-001](ADR.md#adr-20260613-001).
#### Changed

- CloudShell now distinguishes host topology from installed environment
  capabilities. A CloudShell host application is the ASP.NET Core app that
  hosts the CloudShell UI, the Control Plane, or both. A CloudShell environment
  is the managed local, team-owned, or on-premise cloud-like environment backed
  by Control Plane resource state, installed capability packages, and one or
  more UI hosts. The CloudShell UI and Control Plane remain separate
  application surfaces even when combined in one process. Use "capability
  package" for NuGet-distributed installable environment capabilities that can
  include Control Plane providers, resource type definitions, declaration
  helpers, provider-owned services, Resource Manager UI integrations, shell
  views, and client helpers. The extension entry points inside those packages
  are the in-process registration mechanism used by host applications. Reserve
  "workload" for runtime application execution concerns such as application,
  process, project, or container-backed resources.
  Programmatically declared resources can run from a combined local-development
  host process, but they are managed by the same local Control Plane, which
  remains the owner of declarations, lifecycle policy, provider dispatch, and
  resource projection.
  Decision: [ADR-20260614-001](ADR.md#adr-20260614-001).
- The next MVP product focus is the application environment management path:
  container applications, app-owned exposure and application-level discovery,
  virtual networks, public endpoint exposure, load-balancer routes, and
  DNS/name mapping. The UI should make this path understandable and operable.
  Container applications are now tracked by a dedicated proposal so
  `application.container-app` remains the managed-service resource while host
  placement, deployment/revision history, storage, identity, networking, and
  DNS each keep their own focused proposal boundaries.
  Normal container app exposure should not require a `cloudshell.service`
  resource in the MVP; container apps are the stable deployment, replica, and
  exposure artifacts. Keep `cloudshell.service` optional for logical facades,
  imported provider-native services, non-application targets, or advanced
  routing. Provider-native service objects, such as Kubernetes Services, are
  materialization details unless explicitly projected by a provider.
  This distinction is model-layer separation, not a permanent ban on mapping:
  a future orchestrator may materialize an explicitly modeled
  `cloudshell.service` as its provider-native service primitive, or derive an
  orchestrator descriptor from it, when it represents a service unit.
  Load-balancer route resolution and the Resource Manager load-balancer create
  flow now allow `cloudshell.service` resources as optional facade targets
  while continuing to make direct application targets the normal path.
  The Resource Manager Service registration UI now describes Service resources
  as explicit service units/facades so users do not treat them as required for
  ordinary container app endpoint exposure.
  Application registration UIs now allow explicitly modeled Service resources
  as references, so an app can depend on a deliberate service facade without
  making Service resources mandatory for all app exposure.
  Service resources are also documented as a potential shared frontend for
  manually composed service units or replica sets, such as several web
  application instance resources behind one Service endpoint that a load
  balancer targets. Load-balancer route resolution now expands a
  `cloudshell.service` target to its configured target resources when a
  matching Service definition is available, so providers receive concrete
  backend targets for the manual replica-set pattern. Treat this as bounded
  support for explicitly modeled Service facades, not the next implementation
  focus. Further `cloudshell.service` semantics should wait until the shared
  deployment/orchestrator service model is designed with container apps.
  For MVP, DNS/name mapping can start as logical resource projection,
  relationship display, validation, and provider-materialization diagnostics;
  real public DNS propagation and provider-backed network-level service
  registries remain post-MVP unless a concrete sample needs them sooner. The
  first logical projection slice is now in place: programmatic declarations can
  add `cloudshell.dnsZone` resources and child `cloudshell.nameMapping`
  resources that record host names, target resources, target endpoint names,
  exposure scope, and provider intent for Resource Manager inspection.
  Application overview pages now also surface inbound logical name mappings so
  users can see which internal DNS-style names or custom domain names point at
  a target application endpoint. DNS zones and name-mapping resources now
  project logical conflict status when multiple mappings claim the same host
  name in the same exposure scope, and generated Resource Manager overviews
  surface those conflicts as diagnostics instead of leaving them only as raw
  attributes. Name-mapping resources also now project materialization status:
  mappings without a publishing provider are marked as logical-only and shown
  as diagnostics so users know CloudShell is modeling the name but not
  publishing DNS records for it. The Load Balancer sample now declares a
  logical Local DNS zone for `app.cloudshell.local` and
  `api.cloudshell.local` that targets the public load-balancer frontend,
  demonstrating the distinction between host routing and DNS/name publication.
  Resource Manager generated diagnostics now
  also warn when a selected name-publishing provider resource is missing or
  does not advertise the DNS publisher capability. DNS zones and name mappings
  are registered as inspectable Resource Manager resource types. Resource
  Manager can now create a DNS Zone and optionally include one initial name
  mapping, and it can add standalone name mappings to an existing DNS zone.
  Name mappings are now registered as platform child resources so the normal
  Resource Manager delete flow can remove a mapping from its parent DNS zone
  and refresh the zone dependencies. Update editing for existing name mappings
  remains deferred.
  DNS zones and name mappings do not expose lifecycle status because they are
  logical model resources rather than runtime services. `Resource.State` is
  optional; `null` means no lifecycle status is produced, while `Unknown`
  remains the value for lifecycle-aware resources whose provider cannot
  determine current status. Provider-backed DNS publication should instead use
  an explicit `reconcileNameMappings` action. The initial
  `INamePublishingProvider` contract and DNS zone action are now in place for
  zones with provider intent, including action-availability reasons when the
  selected publisher is invalid or no activated implementation can reconcile
  it. The first concrete local development publisher now supports exact host
  mappings through `local-hostnames`, `UseLocalHostNames()`, and
  `reconcileNameMappings`, writing a CloudShell-managed block to a hosts-file
  style target. System hosts-file reconciliation now attempts a best-effort
  resolver cache refresh with fixed platform commands, while custom
  hosts-file targets skip refresh for safe testing and inspection. The Load
  Balancer sample now uses the explicit `cloudshell.local` suffix and
  documents `CLOUDSHELL_LOCAL_HOSTS_FILE` for safe inspection without
  modifying the system hosts file. Resource Manager DNS zone and name-mapping
  create flows can now choose the local host-name publisher and warn about
  `.local` suffixes before creation. Wildcard
  suffixes, public DNS propagation, provider-backed network-level service
  registries, provider runtime publish diagnostics, and observed applied,
  unknown, drifted, or failed materialization state remain provider-specific
  follow-up work.
  Decision: [ADR-20260614-002](ADR.md#adr-20260614-002).
- Storage and identity are also MVP differentiators from Aspire-style local
  orchestration. CloudShell should model volume resources and volume mappings
  so stateful services can be managed through Resource Manager, and the
  identity model should be validated against at least one third-party
  OIDC/OAuth provider such as Keycloak, Auth0, or Okta in addition to the
  built-in development provider. The first Keycloak sample now validates
  user-facing OIDC sign-in and role claim mapping against the existing
  CloudShell authorization service and declares the external provisioning
  boundary, resource identity binding, and scoped grant so the provider-neutral
  provisioning path is exercised. The sample-scoped Keycloak provisioner now
  creates confidential clients, client roles for declared grants, service
  account role assignments, and token mappers for
  `cloudshell.resource-permission` claims. Identity provider setup/bootstrap is
  now distinct from resource identity provisioning through a provider-neutral
  setup hook and Control Plane endpoint; the Keycloak sample uses it to
  reconcile the UI client's realm-role claim mapper. Runtime credential
  delivery is now separated into a provider-neutral environment hook, and the
  Keycloak sample uses it to inject the standard `CLOUDSHELL_IDENTITY_*`
  contract for sample-created resource clients. Configuration Store and
  Secrets Vault now use shared bearer validation that can accept built-in
  authority tokens or configured external OIDC/OAuth JWT tokens before applying
  scoped `cloudshell.resource-permission` claims. The Third-party Identity
  sample now declares a Keycloak-provisioned ASP.NET Core workload that uses
  `DefaultCloudShellResourceCredential` to call Configuration Store with a
  Keycloak-issued token. The remaining validation step is automated
  end-to-end smoke coverage for that container-backed identity infrastructure.
  Decision: [ADR-20260614-003](ADR.md#adr-20260614-003).
- ASP.NET Core project declarations now have an explicit `AsContainer(...)`
  hook for conversion into `application.container-app` resources. The
  converted resource keeps project metadata in the workload descriptor and
  projects as a container build workload; the default local runner uses the
  .NET SDK container publish path when no Dockerfile is supplied, or a
  Dockerfile build path when the project declares one.
- ASP.NET Core project hot reload is opt-in. Project resources run with plain
  `dotnet run` by default; when `hotReload: true` is declared, CloudShell runs
  `dotnet watch --non-interactive` and sets
  `DOTNET_WATCH_RESTART_ON_RUDE_EDIT=true` so rude edits restart instead of
  blocking on the watch prompt.
- ASP.NET Core project endpoints have an explicit source order: programmatic
  endpoint declarations win, `launchSettings.json` is used only when
  `WithLaunchSettingsEndpoints()` is declared, and the provider otherwise
  assigns a stable local development endpoint. Resource Manager UI create/update
  flows remain manual and do not read launch settings; if a UI launch-settings
  option is added later, it should be disabled when explicit endpoints are
  configured. Broader resource exposure should remain explicit.
  Decision: [ADR-20260613-004](ADR.md#adr-20260613-004).
- Application overview reference rows now evaluate declared resource-permission
  grants for identity-bound configuration and secret references, showing
  granted access separately from missing grant requirements.
- Endpoint ownership is split between Resource Manager and providers. Resource
  Manager prevents CloudShell-owned platform resources from claiming the same
  concrete host/port assignment and now runs advisory local host-port
  availability preflights for platform-owned network, service, and
  load-balancer endpoints. Host/runtime providers still own final bind/publish
  failures. Dangling external processes or containers surface as diagnostics,
  not as platform-owned endpoint reservations.
- Load-balancer apply/start/stop actions now participate in resource action
  availability evaluation. Missing selected providers, host resources, route
  targets, and target endpoints surface as action capability reasons before the
  user invokes the action.
- Resource Manager generated overview pages and the resource list side blade
  now show inbound DNS/name mappings for any target resource, aligning generic
  app-exposure inspection with the provider-specific application overview.
- Resource Manager generated diagnostics also inspect network endpoint mappings
  and name missing provider resources, missing endpoint-mapper capability, and
  unresolved source or target resources/endpoints before a reconcile action is
  invoked.
- Network endpoint-mapping reconcile actions now participate in action
  availability evaluation. Invalid mapping sources, missing target endpoints,
  unavailable mapping providers, missing endpoint-mapper capability, and
  unavailable host-networking provisioners surface as disabled-action reasons
  before the user invokes reconcile.
- The load-balancer fluent API now uses `UseContainerHost(...)` and
  `UseDefaultContainerHost()` for placement so container-host assignment is
  explicit in the user-facing declaration model.
- Docker host resources now advertise the `container.host` resource capability,
  and Resource Manager uses that capability when populating load-balancer
  container-host choices while retaining a fallback for older host resources.
  Decision: [ADR-20260610-001](ADR.md#adr-20260610-001).
#### Fixed

- Control-plane-scoped local process cleanup now waits for captured child
  processes after terminating the process tree. This prevents wrappers such as
  `dotnet run` from exiting while the actual ASP.NET Core child process keeps a
  development port bound.
  Decision: [ADR-20260614-004](ADR.md#adr-20260614-004).
- Local process Start action availability now preflights loopback endpoint
  ports for non-container application resources. If a dangling process already
  owns a configured development port, Resource Manager can show a stable
  "address already in use" reason before the provider attempts to start the
  process.
- Container app Start action availability now preflights local host-published
  endpoint ports, including app-owned ingress ports, so Resource Manager can
  show the same stable occupied-port reason before the Docker-backed runtime
  path attempts to bind the port.
- Load-balancer setup now validates route references and exact route conflicts
  before persisting the platform resource, so routes must reference compatible
  entrypoints, entrypoint names and route IDs must be unique after
  normalization, and duplicate matches on the same entrypoint are rejected
  before provider configuration is written.
- Resource Manager generated diagnostics now surface load-balancer readiness
  issues for missing selected host resources, missing route target resources,
  and missing route target endpoints. The default host marker is treated as the
  implicit container-host selection and displayed as `Default container host`
  instead of a broken resource reference.
- Load-balancer action availability now revalidates route shape before apply
  and lifecycle execution, so persisted or loaded definitions with conflicting
  route matches report a stable unavailable reason before provider dispatch.

#### Samples

- The Project Reference sample now demonstrates distributed tracing across two
  ASP.NET Core web services. The shared ServiceDefaults project uses
  OpenTelemetry ASP.NET Core and HttpClient instrumentation, adds sample
  application spans, and exports span summaries to CloudShell trace ingestion.
  This sample is the current proving ground for a Zipkin-style service-aware
  trace waterfall while keeping traces separate from resource activity and
  logs. The intended trace detail direction is a clickable waterfall with a
  service legend, span details, and links from spans to related logs, activity
  entries, and Resource Manager details.
  Decision: [ADR-20260613-002](ADR.md#adr-20260613-002).
- The host virtual-network sample smoke test now verifies the projected public
  endpoint, endpoint mapping, reconcile action, and reconcile capability state
  so the sample catches API/action drift across macOS and non-macOS hosts.

### 2026-06-13

#### Added

- The first post-MVP target is an initial on-premise hosting scenario. It
  should prove acceptable Resource Manager operations, provider-backed
  cross-platform networking, virtual networks, ingress/public endpoint mapping,
  DNS/name mapping, network-level service discovery, event/integration points,
  and more complex validation samples. Resource Manager read-only mode is now
  available as the `ResourceManager:ReadOnly` UI host setting so
  local-development or programmatic-declaration environments can be inspected
  without letting UI writes override the declared graph.
  Decision: [ADR-20260614-005](ADR.md#adr-20260614-005).
- Resource Manager now makes that bridge navigable: Activity entries and
  structured log metadata link trace IDs to the Traces view, and the Traces
  view can filter retained spans by trace ID.
- Application resources can project transient `Starting` state from
  provider-owned runtime observations while start/restart work is in progress.
  Stale starting observations fall back to stopped so a crashed host does not
  leave an application permanently starting.

#### Changed

- MVP work is now prioritized around convergence of the flows that already
  work: reliable samples, Resource Manager detail polish, settings/secrets
  references, opt-in built-in identity, lifecycle actions, activity records,
  diagnostics, and stable local/default host behavior. Broad IAM, workflow
  automation, remote-host completeness, runtime-managed resources, and rich
  deployment history should not move ahead of those release-shaping slices
  unless they block the supported MVP samples.
- Control Plane resource provider registration and CloudShell UI integration
  registration are separate extension surfaces even when hosted in one ASP.NET
  Core process. User-facing providers are generally expected to ship both the
  Control Plane provider behavior and the matching Resource Manager UI
  contributions.
- CloudShell UI extensions have layered responsibilities: the base UI
  extension architecture contributes shell views and navigation; Resource
  Manager UI extensions build on that architecture for resource-specific UI;
  Control Plane resource providers remain non-UI resource behavior.
- Resource action capability reasons include authorization denial messages with
  the target resource ID, so Resource Manager can explain disabled resource
  actions consistently with action execution failures.
- Authentication-disabled local development still allows all operations by
  default, but hosts and tests can opt into mock-principal permission-boundary
  evaluation with `Authentication:EvaluateClaimsWhenDisabled`. That mode keeps
  the ASP.NET Core authentication pipeline disabled while evaluating normal
  CloudShell permission, resource-group, resource, and resource-permission
  claims on the supplied authenticated principal.
- Resource events can now capture W3C `traceId` and `spanId` from the current
  activity, persist that context, filter activity by trace ID, and project the
  same context into Activity log entries. This gives local distributed-app
  debugging a direct bridge between resource activity, logs, and traces without
  merging those signal types.
- Provider logs and resource events are separate concerns. `ILogProvider` and
  `ILogManager` remain source-oriented operational log abstractions, while
  `ResourceEvent`, `IResourceEventStore`, and `IResourceEventManager` form the
  platform-owned resource activity stream. Resource events are now persisted
  through the Control Plane persistence store and queryable by resource, event
  type, actor, and time range through the Control Plane API and remote client.
  Resource Manager now shows a generated Activity tab backed by
  `IResourceEventManager`, with filters for event type, actor, and time range
  plus action/event group summaries; the generated Activity log remains a
  compatibility view adapter over that stream for log consumers.
  Broader structured logging, audit, diagnostics, metrics, traces, retention,
  and non-text payload decisions are tracked in
  `docs/proposals/core/logging-infrastructure.md`.
- Container host abstraction work now uses host-oriented public names:
  `ContainerHostDescriptor`, `ContainerHostResourceTypes.ContainerHost`,
  `IContainerHostProvider`, `IContainerHostResolver`, `UseContainerHost(...)`,
  `ContainerHostId`, and `WithContainerHost(...)`. `UseDocker()` registers the
  implicit local Docker host through the host provider contract. Control Plane
  container-workload validation and Docker Compose materialization require the
  shared resolver instead of keeping provider-local or engine-compatible host
  lookup paths.
  Decision: [ADR-20260610-001](ADR.md#adr-20260610-001).
- Application app-setting and environment-variable updates now emit
  platform-owned configuration activity events using
  `event.configuration.appSettings.updated` and
  `event.configuration.environmentVariables.updated`, without logging resolved
  values or secret material.
- Standardized image and replica update activity event types as
  `event.deployment.image.updated` and
  `event.deployment.replicas.updated`, with Resource Manager display names and
  grouping aligned to the persisted event type names.

#### Fixed

- During normal Control Plane shutdown, Resource Manager stops running
  host-scoped workloads through the standard lifecycle action path with
  `host-shutdown` as the trigger. Shutdown uses the orchestration catalog
  lifetime signal, skips detached workloads, stops dependents before their
  dependencies, and uses internal system authorization instead of depending on
  the current request user. Provider disposal still terminates any remaining
  control-plane-scoped local process tree as a final safety net, and shutdown
  waits briefly for those processes to exit so host-scoped applications do not
  keep running after the CloudShell host stops. In local development, Ctrl+C
  follows the normal ASP.NET Core host shutdown path. Host-scoped resource
  cleanup uses its own bounded best-effort token instead of propagating the
  host shutdown token, so a cancelled or timed-out server shutdown does not
  crash the Control Plane while it is stopping resources. On startup, the
  Control Plane asks providers to reconcile host-scoped resources before
  declaration auto-start; application process recovery stops stale host-scoped
  PIDs while detached resources remain rediscoverable. Programmatic
  application declarations default host-scoped for local development, while
  UI-created application resources default detached where supported.
- Detached process-backed applications recover by validating persisted PID and
  process start time when the resource definition still exists. Detached
  container-backed recovery is a separate host/runtime concern that should use
  container host identity plus stable container/replica IDs rather than the
  container-host CLI process.
  Decision: [ADR-20260614-004](ADR.md#adr-20260614-004).
- Workload crash recovery is distinct from host restart recovery. Providers
  should project observed stopped/failed state; restart, backoff, and
  provider-native recovery policy belong in the orchestrator/runtime policy
  layer.
  Decision: [ADR-20260614-004](ADR.md#adr-20260614-004).
- Application lifecycle operations, including host shutdown cleanup, emit
  host-console lifecycle log entries in Development environments for local
  diagnostics. Broader operational logging remains a separate policy decision
  so production log volume and persisted resource events/audit can be designed
  intentionally.
- Application Start/Restart capabilities now preflight reference-backed app
  settings and environment variables for missing configuration or Secrets
  Vault target resources and missing identity read grants before dispatching
  orchestration, without resolving or exposing referenced values.
- Added provider-owned Start/Restart capability preflight for reference-backed
  application settings so missing reference targets or missing identity read
  grants disable the action before orchestration dispatch.

#### Samples

- CloudShell is an open platform. Built-in services and samples should dogfood
  the same public integration points, identity model, service APIs, lifecycle
  contracts, diagnostics, and authorization surfaces that extension authors and
  third-party service authors use unless a documented transitional exception is
  needed. Internal capabilities can graduate into public APIs when they become
  generally useful for integrators and the platform owns the contract; the
  resource-permission claim evaluator is now exposed through
  `CloudShell.Abstractions` as a platform-owned authorization integration and
  used by built-in services. The Configuration Store and Secrets Vault backing
  services now use the shared built-in bearer middleware plus that public
  preview claim evaluator instead of validating resource tokens directly in
  each endpoint handler. The same middleware now supports service-bearer
  validation for external OIDC/OAuth JWTs through `Authentication:ServiceBearer`
  settings so built-in and third-party identity providers use the same
  protected-service authorization path. `DefaultCloudShellResourceCredential`
  is now the
  public-preview resource credential chain for authored and built-in services;
  its first source dogfoods the injected `CLOUDSHELL_IDENTITY_*` environment
  contract. Application and container resource providers own injecting that
  credential acquisition environment when they start identity-bound workloads
  or project workload descriptors for container orchestration, while service
  endpoints remain a normal service discovery or explicit configuration
  concern. Container app declarations can opt into the current application-level
  service discovery mapping for referenced resources, and descriptor-based
  orchestrators receive the same `services__...` environment shape. The remote
  Control Plane client can accept the credential directly through SDK-style
  constructors and DI registration so resource-hosted authored services can
  call platform APIs without passing raw bearer tokens. The
  Configuration Store and Secrets Vault service APIs now have matching
  public-preview SDK clients in `CloudShell.Configuration.Client` and
  `CloudShell.Secrets.Client`, backed by the lightweight `CloudShell.Client`
  credential package. They accept the same resource credential without dragging
  in full Control Plane abstractions, own their service-specific
  `IConfiguration` integrations, and are dogfooded by the Settings and Secrets
  sample. `docs/service-discovery.md` now documents the current
  application-level service discovery model, including the
  `Microsoft.Extensions.ServiceDiscovery` dependency required by applications
  that resolve logical service URIs.
  Decision: [ADR-20260613-003](ADR.md#adr-20260613-003).
- Web samples carry `hostsettings.json` with `environment` set to
  `Development`, and load that host setting before creating the ASP.NET Core
  `WebApplicationBuilder` so local sample runs show the development lifecycle
  logs. The helper also adds `hostsettings.json` to builder configuration; the
  pre-builder read is needed because minimal hosting selects the environment
  while the builder is created.

### 2026-06-11

#### Changed

- Resources can project an optional resource identity binding with kind, stable
  name, provider ID when resolved, subject, scopes, and non-secret claim
  metadata. The Control Plane API and remote client expose this as
  `ResourceResponse.identity`.
- Programmatic resource declarations support one optional identity binding per
  resource. Builders can declare a concrete provider binding with
  `WithIdentity(...)` or declare only identity intent with `RequireIdentity(...)`;
  Resource Manager projects the binding and reports unresolved providers
  through diagnostics. Authentication-disabled local development can use a
  mock/development provider, but that is only one development path before
  switching the same resource to Microsoft Entra ID or another production
  provider.
- Programmatic declarations can record permission grants with
  `target.Allow(source.Identity, permission)` and evaluate those grants through
  `ResourcePermissionGrantEvaluator` and the Control Plane API. Resource action
  execution can carry an explicit acting resource identity; Resource Manager
  evaluates declared grants for that identity and does not fall back to the
  current user's permissions in that path. The generated Resource Manager
  overview displays basic identity binding metadata when present, while a
  separate generated Identity tab appears for identity-enabled resources and
  contains declared grants plus the provisioning command. A provider-neutral
  `IResourceIdentityProvisioner` contract and Control Plane
  provisioning planner can group declared identities and matching grants by
  resolved identity provider. Programmatic declarations can call
  `ProvisionIdentityOnStartup()` so the Control Plane asks the provider to
  provision a declared identity during startup, before auto-started or
  manually started workloads need it. A provider-neutral provisioning status
  contract and HTTP endpoint let Resource Manager query provider-owned observed
  state instead of storing that state in resource metadata. The built-in
  development provider can provision an in-memory client-credentials client for
  a resource identity, report whether that client is registered, and project
  declared grants as scoped resource-permission token claims, with compatibility
  permission/resource claims for older callers. The Settings and Secrets sample
  demonstrates a Web API identity with read access to Configuration Store and
  Secrets Vault target resources while preserving reference-backed environment
  variables. The Web API identity is provisioned on Control Plane startup,
  acquires a bearer token from the built-in authority, and calls the
  provider-backed Configuration Store and Secrets Vault HTTP services with
  scoped resource-permission claims instead of configuration-store or
  vault-specific auth secrets. HTTP tests now verify that provisioned built-in
  resource identity tokens respect read, lifecycle action, and
  identity-management permission boundaries through the Control Plane API.
  Provider definitions can now name a separate provisioning resource, and
  provisioning requires
  `CloudShell.Identity/provisioningServices/identities/provision/action` or
  `resources.manage` on that provisioning resource in addition to
  `resources.manage` on the target resource. Provisioning-status reads require
  `resources.read` or `resources.manage` on both the target resource and the
  provisioning resource.
  Configuration and Secrets providers now require matching grants when an
  identity-bound resource resolves configuration entries or secrets. The
  resource owns the identity and permission requirements; the managed
  process/container/service handles safe runtime transfer of the resolved
  values. Identity-provider resource modeling, durable concrete external
  authority registration and status reconciliation, identity management UI,
  multiple identities, and provider-backed managed identity lifecycle remain
  future resource identity work.

#### Documentation

- `docs/resource-identity-and-permissions.md` is the current-state feature
  documentation for resource identity and permissions.
  `docs/proposals/core/identity-and-access.md` is the consolidated proposal
  tracker for open design, decisions, and remaining implementation work.

### 2026-06-10

#### Added

- Added the first built-in Secrets Vault slice: `AddSecretsVault(...)`
  programmatic resources, `vault.Secret(...)` reference helpers, a
  secrets-provider resolver implementation, multiple vault support, and
  template export that preserves secret names without exporting secret values.
- Added Resource Manager UI for creating, inspecting, updating, and deleting
  built-in Secrets Vault resources. Existing secret values are masked in the
  UI and preserved unless replaced.
- Container app replicas can now be updated as an explicit desired count
  through the domain manager and `PUT /api/container-apps/v1/{containerAppId}/replicas`.
  This is not autoscaling: richer replica health, placement, traffic splitting,
  and backend-pool behavior remain future design work. Provider-owned runtime
  containers should be named by convention from the parent container app when
  replicas are materialized.
- Added `ResourceOrchestratorService` as the orchestration-layer service
  artifact for a stable workload. Container apps produce this descriptor today.
  It groups the provider-facing implementation for a service unit, including
  replicas, ports, dependencies, networks, endpoint bindings, and related
  provider-owned runtime services such as app ingress. Docker Compose now
  renders Compose services from that descriptor, including replica count,
  ports, dependencies, and networks, instead of treating workload configuration
  as the service directly.
  The existing `cloudshell.service` resource remains a distinct optional
  platform exposure or facade resource for stable endpoints over non-app
  targets, multiple targets, imported provider-native services, or advanced
  routing; it is not required for normal container app exposure, but future
  orchestrators may intentionally map it to provider-native service concepts
  when the resource is the service unit. Do not expand this area further until
  the deployment and orchestrator service model is settled.
- Added the first settings/reference implementation slice: public
  `AppSetting`, `ConfigurationEntryReference`, and `SecretReference` contracts,
  application builder APIs for literal/reference-backed app settings and
  environment variables, configuration-store entry reference helpers, and
  runtime resolution for non-secret configuration entries.
- Added programmatic host-configuration source resources that expose selected
  host `IConfiguration` keys through configuration-entry references.
- Added built-in Secrets Vault programmatic resources and provider-backed
  secret reference resolution.
- Added built-in Secrets Vault Resource Manager UI for provider-owned vault
  management.

#### Changed

- Standard lifecycle resource actions map to the Azure RBAC-style
  `CloudShell.Resources/resources/lifecycle/action` operation permission.
  Custom actions can declare narrower Azure-style operation permissions and
  otherwise use `CloudShell.Resources/resources/actions/execute/action`.
  `resources.manage` remains a compatibility superset for resource actions.
- Resource identity provider selection now has a catalog abstraction. Concrete
  provider bindings resolve by provider ID; required-but-unresolved bindings
  resolve to the configured default provider, with a single registered provider
  used as the implicit default. Control Plane hosts can register providers and
  the default through `ResourceIdentity` configuration, and programmatic
  declarations can register provider definitions and select a default provider
  with `AddIdentityProvider(...)` and `UseDefaultIdentityProvider(...)`.
  Unresolved identity providers are reported through resource model diagnostics.
  First-class identity-provider resources, resource-group or parent-resource
  inheritance, durable external authority registration, and provider-backed
  managed identity lifecycle remain future resource identity work.
- Settings and secrets are being split into explicit reference-backed resource
  configuration. Application resources now have app-setting metadata,
  configuration-entry references for non-secret settings, and secret-reference
  placeholders for vault-backed values while secret storage remains provider
  owned.
- Host applications can explicitly expose selected `IConfiguration` entries
  through host-configuration source resources for development scenarios. These
  sources resolve through the same configuration-entry reference path as
  configuration stores and do not expose the entire host configuration surface.
- Split the provider-owned runtime service names around product boundaries:
  `CloudShell.ConfigurationStoreService` serves configuration-store entries,
  and `CloudShell.SecretsVaultService` serves Secrets Vault secrets.
- Environment-variable assignment is a resource capability, not an
  application-only UI feature. Resources that advertise the capability can use
  the shared Resource Manager environment tab to assign literal values,
  configuration-entry references, or Secrets Vault references through a
  provider-owned configuration contract.
- Application resource templates preserve reference-backed app settings and
  environment variables by carrying configuration-entry references and Secrets
  Vault references without embedding secret values.
- Secrets Vault registration is available through a separate
  `AddSecretsProvider()` path, while `AddConfigurationProvider()` keeps
  compatibility by registering both configuration stores and Secrets Vault
  support unless the Secrets provider is already registered.
- Orchestrator-specific services, backends, deployments, and runtime
  containers are implementation details below the stable container app
  resource. The app exposes image/revision and replica desired state; providers
  map that state to Docker Compose, Kubernetes, the default local runner, or
  another runtime without exposing those implementation objects as Resource
  Manager targets.
- The default orchestrator now owns replica instance fan-out for container app
  services, and load-balancer route resolution can expand a port-based route to
  a replicated container app into convention-named backend targets for Traefik
  file-provider output.
- The default Docker-backed container app runner now places app instances on a
  shared user-defined Docker network so convention-named replica containers can
  be resolved by provider-owned runtime infrastructure such as Traefik. The
  Traefik provider can optionally manage a provider-owned runtime container on
  the selected Docker host. Managed load-balancer resources now expose standard
  Start/Stop lifecycle actions, persist provider-owned runtime state, apply the
  latest dynamic configuration during Start, and ask the provider to clean
  runtime state during resource Delete. Apply remains the configuration
  reconciliation action.
- Replicated container apps now own app-specific ingress for the default path.
  The default Docker runner starts a provider-owned Traefik ingress container
  automatically during app start/restart for replicated HTTP/TCP endpoints, and
  the Docker Compose generator renders a Traefik sidecar plus labels for
  replicated services with published HTTP/TCP ports. Explicit
  `cloudshell.loadBalancer` resources remain the higher-control gateway
  scenario rather than the normal app endpoint path.

#### Samples

- Added a Settings and Secrets sample for the resource-assignment path: a
  programmatically declared Web API resource receives environment variables
  from configuration-entry and Secrets Vault references, provisions its
  resource identity, and reads provider-backed Configuration Store and Secrets
  Vault services with a bearer token from the built-in authority.
- Added a Settings and Secrets sample that demonstrates assigning
  configuration-entry and Secrets Vault references to a Web API resource's
  environment variables and using a provisioned resource identity to read the
  backing services without service auth secrets.

#### Documentation

- Resource operation permissions must be documented per resource type or class
  as they are added. Network endpoint reconciliation now uses
  `CloudShell.Network/networks/reconcileEndpointMappings/action`, and
  load-balancer configuration apply now uses
  `CloudShell.Network/loadBalancers/applyConfiguration/action`.
  Common operation constants live in `CommonResourceOperationPermissions`;
  resource-type-specific operation constants live in dedicated classes such as
  `NetworkResourceOperationPermissions` and
  `LoadBalancerResourceOperationPermissions`.

### 2026-06-09

#### Added

- Network resources now distinguish host, logical, and virtual network kinds.
  When no network is created, the platform projects a default host network.
  Virtual networks reuse endpoint requests and mappings while advertising
  virtual-network and ingress capabilities.
- Docker now projects configured local and remote Docker runtime connections as
  `docker.host` container host resources. UI language uses container host,
  while `container.host` remains the future generic resource-type direction for
  non-Docker providers.
- The first load-balancer implementation slice adds a platform load-balancer
  resource model, fluent route declarations, API/client projection, generated
  Resource Manager route display, an apply-configuration resource action, and a
  Traefik file-provider implementation that writes dynamic HTTP/TCP
  configuration from stable resource routes.
- Added Docker host definitions for local and remote endpoints, safe host
  endpoint projection, per-host Docker clients, remote host builder APIs, and
  group-scoped duplicate Docker host validation.
- Added host/logical/virtual network primitives, an `AddVirtualNetwork(...)`
  declaration helper, and a replaceable host-local network environment for
  default endpoint assignment across Windows, macOS, and Linux.

#### Changed

- Container app and Docker host configuration UI exposes registry settings,
  and container app details show the latest projected revision.
- Network resources project endpoint mappings as first-class resource data.
  Resource Manager shows mappings on the network resource and read-only network
  exposure on mapped target resources, instead of treating exposure as a
  dependency or encoded attribute.
- Platform-owned network, service, and load-balancer endpoint assignments are
  validated for concrete host/port socket conflicts before registration,
  including conflicts where two endpoints use different protocol labels for
  the same local socket. The same create path now runs an advisory local
  host-port availability preflight so dangling external processes or
  containers fail fast with a stable Resource Manager error instead of
  surfacing only as a later bind failure. Endpoint mapping reconciliation also
  validates that mapping sources belong to the reconciled network and are not
  reused across multiple mappings.
- Provider-owned resources can create and manage implementation containers as
  runtime state or child resources without becoming container app resources.
  The stable resource, such as a load balancer, owns the user-facing lifecycle.
  Decision: [ADR-20260609-002](ADR.md#adr-20260609-002).
- `IResourceManager` publishes coarse `ResourcesChanged` notifications after
  resource-manager mutations. Resource Manager listens for those notifications
  and also polls the inventory so provider-discovered changes, such as runtime
  containers appearing or status changing outside CloudShell, update visible
  resource rows without manual refresh.
- Defined artifact implementation guidelines for resource-model artifacts,
  including ownership, projection, API/client mapping, provider boundaries, UI
  responsibilities, end-to-end resource type implementation, and verification
  expectations.

#### Fixed

- Added platform endpoint assignment conflict validation for network, service,
  and load-balancer resources, plus endpoint mapping source ownership and
  duplicate-source validation during reconciliation.
- Added host-readiness projection for default virtual networks and Resource
  Manager settings warnings when a virtual network is running in logical-only
  host-local mode.

#### Samples

- The load-balancer sample declares a selected container host, mock web/API/TCP
  container-app targets, and a Traefik-backed public load balancer. Its smoke
  test invokes the advertised apply action and verifies the generated dynamic
  configuration file.

### 2026-06-08

#### Added

- Added a remote `IControlPlane` implementation for split hosting.
- Added remote Control Plane authentication coverage.
- Added internal Control Plane resource-state tests.
- Added resource action capability modeling.
- Added hypermedia resource actions to API resource responses.
- Added Resource Manager projection coverage for registered roots, dynamic
  children, declaration-assigned parents, group inheritance, and parent graph
  cycle safety.
- Added delete/action contract-error coverage for missing resources, missing
  actions, unsupported providers, permission denial, dependent warnings, and
  delete capability alignment.
- Added client API helpers for canonical resource action IDs, resource action
  lookup, capability lookup, and manager-driven lifecycle action execution.
- Added a user-scoped CloudShell environment settings provider with selectable
  local or Control Plane-backed storage and theme/navigation preference
  integration.
- Added uniform resource attributes for class-defining, non-secret provider
  details such as workload kind, image, endpoint count, service port count, and
  configuration entry count.
- Added `ResourceClass` filtering to resource queries, the Control Plane API,
  and the remote client.
- Added generic declaration metadata for `ResourceClass` and non-secret
  attributes, and projected that metadata through Resource Manager overlays.
- Added `ResourceClass` and non-secret attribute metadata to resource creation
  commands, HTTP requests, the remote client, and provider creation requests.
- Added generated Resource Manager detail views for resources without
  provider-owned detail routes, tabs, or update components.
- Added first-class dependency auto-start failure details with a stable
  `dependencyAutoStartFailed` Control Plane error code, dependency path, blocked
  dependency, and concrete failure reason.
- Added explicit start-after-create support for resource creation commands and
  runnable application registration UI, with provider policy carrying the
  default checkbox intent.
- Added a domain image update command for top-level container app resources,
  exposed through a Container Apps revision API rather than a resource-specific
  core Resource Manager route, with actor-attributed resource events for
  traceability, application-provider console logs for underlying container
  output, split-host client mapping, and documented registry-push deployment
  procedure.
- Added a Resource Manager overview deployment affordance for container app
  resources that updates the image through the domain `UpdateResourceImageAsync`
  operation and refreshes the projected image/revision.
- Added resource capability projection, networking capability identifiers,
  typed endpoint requests, endpoint mapping definitions, and built-in
  `cloudshell.network` builder helpers for manual or auto localhost endpoint
  assignment.
- Added Resource Manager network registration UI support for manual,
  auto-assigned, provider-default, and predefined endpoint requests.
- Added a shared endpoint assignment UI component and reused it across network,
  service, container image, SQL Server, and ASP.NET Core project registration.
- Added endpoint mapping provider selection for network declarations, a
  platform reconcile action that validates source, target, and mapper
  capabilities, and remote Control Plane contract coverage for invoking it.

#### Changed

- The WebUI is the shell surface; the Control Plane is a separately deployable
  service boundary.
- Resource actions are domain operations on resources, not UI actions.
- Resource API responses expose resource actions as keyed hypermedia
  affordances.
- Resource action capabilities are separate signals that describe current
  executability and reasons.
- Provider-owned resource configuration stays separate from platform-owned
  registration/group state.
- Projected resources use one uniform `Resource` shape. Broad behavior is
  modeled with `ResourceClass`, precise identity with `TypeId`, non-secret
  structural facts with `Attributes`, and runtime behavior through
  provider-owned descriptors instead of resource subclasses.
- Programmatic resource builders are declaration-time abstractions that create
  uniform resources and provider-owned configuration; executable, project, and
  container builders expose different authoring conveniences without becoming
  runtime resource types.
- Common executable, project, and container workload builder contracts live in
  `CloudShell.Abstractions`; provider packages own the concrete factory methods
  and implementations that populate provider-specific configuration.
- ASP.NET Core project resources are project-shaped resources with a
  provider-owned process runner; they do not project executable command
  attributes even though the provider starts them through `dotnet`.
- Resource declaration builder APIs use concise resource-oriented names such as
  `IResourceDeclarationBuilder` and `IResourceBuilder` instead of repeating the
  CloudShell product prefix.
- CloudShell environment preferences are user-scoped, workload-agnostic, and
  use one configured storage backend: local UI-host storage or Control
  Plane-backed storage.
- Top-level container app resources own deployment operations such as image
  updates. Container-host providers such as Docker may project runtime
  container resources for inspection, but consumers should not need those
  runtime resource IDs to deploy a new app image.
- Resource-scoped events are the platform traceability stream for operations
  performed on resources, including who or what triggered the operation.
  Standard lifecycle action events such as `action.lifecycle.start` and
  `action.lifecycle.stop` are separate from resulting lifecycle events such as
  `event.lifecycle.starting`, `event.lifecycle.started`, `event.lifecycle.stopping`, and
  `event.lifecycle.stopped`. Both are recorded on the resource whose action or
  lifecycle changes, including dependencies that are auto-started because
  another resource was started. Authors may define custom namespaced actions
  and events; only standard lifecycle action kinds receive Resource Manager
  lifecycle events automatically. The proposed lifecycle orchestration model is
  tracked in [Lifecycle orchestration](docs/proposals/core/lifecycle-orchestration.md)
  so future extension points and event-triggered workflows build on the same
  deterministic action procedure rather than replacing it.
  Resource-type logs remain available for operational detail such as container
  console output.
- Container app image deployments create and project a new app-owned revision;
  runtime container instances/replicas implement a revision but do not define
  the stable revision identity.
- Container app resources and Docker resources can specify a non-secret
  container registry value, projected as `container.registry`; both default to
  Docker Hub (`docker.io`). Registry credentials are provider-owned
  configuration and use a username plus password environment variable
  reference instead of projecting secrets through resource attributes.
- Networking is modeled through resources and capabilities. Resources can
  advertise endpoint-source and networking-provider capabilities; network
  resources can reserve or auto-assign endpoint requests and record endpoint
  mappings while richer networking behavior remains provider-owned.
- Removed legacy `actions` API compatibility from resource responses.
- Clarified that `CloudShell.Abstractions` is the cloud-plane client API and
  that projected resources expose action discovery while managers execute
  commands.
- Renamed the projected domain entity from `CloudResource` to `Resource` and
  added `ResourceClass` projection through in-process resources, the Control
  Plane API, and the remote client.
- Moved executable and project workload builder contracts into
  `CloudShell.Abstractions` alongside the existing container builder contract.
- Renamed the common programmatic resource builder contracts to
  `IResourceBuilder` and `IResourceDeclarationBuilder`.
- Separated ASP.NET Core project declaration and projection from executable
  command details, while preserving project app arguments, environment
  variables, endpoints, service discovery, and process-backed runtime behavior.
- Improved generated Resource Manager detail views with related-resource links,
  endpoint copy/open affordances, health metadata, logs, observability links,
  and action capability reasons.
- Defined resource attribute conventions: dotted lower-camel names,
  string-only non-secret values for MVP, invariant formatting, generated
  display behavior, and provider-specific prefix guidance.
- Split declaration startup autostart from dependency autostart:
  programmatic declarations now use startup autostart semantics with provider
  defaults, while dependency startup uses `WithDependencyAutoStart(...)` and the
  same provider/default precedence.
- Aligned OpenAPI output with the domain-shaped resource projection for
  resources, action affordance dictionaries, attributes, and creation options.
- Reused the shared endpoint assignment UI for executable application
  registration so the built-in registration flows expose consistent endpoint
  assignment controls.

#### Fixed

- Added API boundary validation and invalid-payload contract tests.
- Added direct `IResourceManager` validation for resource creation,
  registration, group assignment, and dependency updates.
- Added contract-level Control Plane errors with API `ProblemDetails` code
  projection and remote client mapping.
- Added resource model class consistency validation for creation requests,
  provider projections, and declaration metadata, with result/diagnostic-based
  model validation.
- Aligned resource template import with the uniform resource validation model:
  invalid template envelopes now return diagnostics without creating resource
  groups or throwing from the domain API.

#### Samples

- Added split-hosting and sample smoke tests.
- Expanded the ResourceHost sample to exercise provider-backed resource
  actions through advertised hypermedia hrefs.
- Grouped sample projects in the solution by sample scenario so logical
  solution folders match the physical `samples/` layout.
- Added a Container App Deployment sample with a local registry resource,
  stopped mock container app, and `sh` deployment script that simulates a build
  by posting a new image tag to the Container Apps revision API.

#### Documentation

- The domain model should be documented across product concepts, public
  abstractions, internal Control Plane services, provider contracts, API
  projection, and UI projection.
- Split application resource documentation into a `docs/resources` area with
  separate pages for executable applications, ASP.NET Core project resources,
  and container apps.

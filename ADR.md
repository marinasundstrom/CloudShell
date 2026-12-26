# Architecture Decision Log

This document records durable CloudShell product and architecture decisions.
It is intentionally separate from [Changelog](CHANGELOG.md), which records
landed implementation changes, and [Roadmap](docs/roadmap.md), which owns
milestone scope and task ordering.

Decision IDs are stable enough to reference from changelog entries and related
docs. When an implementation change follows a decision, the changelog should
link to the decision so the dependency is visible.

## 2026-12-26

### ADR-20261226-044: Observe serving revisions at the runtime

Keep the desired revision in the graph and ask a provider for live serving
evidence. Read access is required even for a caller who just deployed.
An unavailable observation cannot establish readiness or change the commit
result. See [deployment revisions](docs/resource-templates.md#deployment-revisions).

### ADR-20261226-043: Preview through the destination graph planner

Both clients ask the destination to plan with commit disabled. Providers must
keep planning free of side effects. Return resource IDs and change kinds,
without exporting attribute values. A reviewed apply checks an opaque token
against the actor, admitted destination, template, mode and graph version,
then repeats authorization and planning. Graph commit checks the version again.
Direct apply stays available. See [template review](docs/resource-templates.md#deployment-preview).

### ADR-20261226-042: Switch enrollment before retiring tenant sign-in

Extend ADR-20261226-041 with two durable host decisions. Pin the destination
issuer and client for invitation redemption while existing accounts can
still use their original login. Retire that handler only after the switch
has persisted and every established account, including suspended users,
has a validated destination binding. Preserve pending codes and require
destination verification. Recheck the assignment and bindings on restart.
See [enrollment and retirement](docs/installation.md#switch-enrollment-and-retire-the-original-provider).

### ADR-20261226-041: Migrate a tenant login without replacing its user

Extend ADR-20261226-040 with an explicit, opt-in migration from the signup
issuer to the configured second OIDC issuer. Require fresh proof of both
accounts and a separate confirmation in the initiating session. If a link
already exists it must match the destination. Replace the source login and
rotate admission and security stamps atomically on the same Identity user.
Bind the destination issuer, client and login to that account on restart.
Owner recovery and transfer follow the migrated login. Other accounts and
new invitations retain the signup issuer. See [provider migration](docs/administration.md#provider-migration).

### ADR-20261226-040: Keep the original tenant sign-in method authoritative

An existing signup account may attach one optional OIDC identity from a
distinct configured issuer. Require fresh proof of the original method,
fresh verification of the candidate and a one-time review by the initiating
session. Only the original method can authorize removal, ownership changes
or recovery. Store the second login on the same Identity user, scoped to
issuer, subject and client. Preserve role and group assignments and rotate
membership and security stamps atomically. See [linked sign-in methods](docs/administration.md#linked-sign-in-methods).

### ADR-20261226-039: Keep external owner credential recovery at the provider

A provider may reset credentials while retaining the same subject. Require
fresh OIDC authentication as the current linked owner before invalidating
CloudShell sessions. Bind the protected challenge to the installation,
login and security stamp. Recovery rotates the stamp and membership version
atomically, invalidating pending challenges and ownership approvals. Never
change roles, link a replacement subject by email, or add a local password.
See [ownership changes](docs/administration.md#ownership-changes).

### ADR-20261226-038: Require fresh provider authentication for ownership transfer

Bind one short-lived request to the initiating CloudShell session, linked
owner, recipient and account security stamps. Require a fresh authentication
time and the same issuer and subject as the owner. The provider callback
only authorizes review. Explicit confirmation consumes the review and
rechecks both accounts before the existing transactional role exchange.
Keep this state in memory on the single signup host so restart cancels
pending transfers. See [external tenant membership](docs/administration.md#external-tenant-membership).

### ADR-20261226-037: Bind external tenant membership to issuer and subject

Pin a single OIDC issuer and client at opt-in tenant creation. Use the
verified email for initial signup and invitation matching only. Keep the
external login link, CloudShell role, admission version and invitation
consumption in the same Identity transaction. Derive the local principal
from that account. Provider role claims must never grant tenant, service
or resource authority through this enrollment path. See
[external tenant membership](docs/administration.md#external-tenant-membership).

### ADR-20261226-036: Keep signup ownership in versioned local membership

Resolve the [current owner](docs/administration.md#ownership-changes) from
Identity. Keep the installation's initial account ID only for restoring a
founder with no versioned membership yet. A permanent admission grant would
allow stale credentials to survive a transfer. Change both roles, security
stamps and versions in one transaction. Require fresh password proof for
transfer and recovery code issuance. Recovery resets the current owner's
password only and cannot choose a new owner or reopen signup.

### ADR-20261226-035: Bind tenant ownership to verified signup on a fresh host

Keep self-service signup disabled unless the operator explicitly enables it.
A single-environment host can create one tenant. Allocate its ID on the server
and pin the verified identity before running preparation. Publish the assignment
only after committing the local owner and role. Keep guided administrator setup
separate. The [owner role](docs/administration.md#tenant-ownership) exists only
in a signup installation and has no platform or service administration grants.

### ADR-20261226-034: Separate the service directory from workspace connections

Keep service destinations in an independent allowlist. Pin installation,
tenant, environment and caller for each [service request](docs/control-plane-api.md#remote-service-administration).
Delegate the signed-in user and apply authorization at every destination.
A service operation must not bind or expose a workspace client. The
tenant's own administration remains inside its admitted portal.

### ADR-20261226-033: Separate service inspection and tenant membership administration

Read the [directory](docs/administration.md) at the admitted destination.
Service staff can understand membership without receiving resource grants.
Tenant administration can delegate bounded access to new members of that
environment. Keep the two authorities independent and keep platform-wide
account creation, role configuration and resource operations separate.
Persist local invitations and accepted membership with Identity so acceptance
commits credentials, role, scope and membership together.

### ADR-20261226-032: Discover administration capabilities at their owner

Use [destination administration discovery](docs/control-plane-api.md#administration-discovery)
for shared environment tools. Evaluate shell composition and local accounts
in the UI host. Keep navigation advisory and enforce each operation through
its existing manager. A routed shell must never infer destination authority
from a local role or fall back to another environment on failure.

### ADR-20261226-031: Pin the first environment before initializing state

Keep [installation](docs/installation.md) under host administration. Record
the selected scope before provisioning and load it before normal startup
opens databases. Use the existing allocation and preparation contracts.
Publish the assignment after committing the administrator. An interrupted
installation must resume with the same scope. Never store setup passwords
in the assignment or expose a remote reconfiguration endpoint.

### ADR-20261226-030: Keep interactive credentials in the OS store

Bind each [interactive login](docs/cli.md#interactive-sign-in) to a
random reference, the installation URL and the verified actor. Store
only the reference in context metadata. Interactive contexts never
fall back to ambient credentials. Delete the OS entry on local logout.
Keep profile and unattended workflows independent.

### ADR-20261226-029: Approve CLI sessions in a browser

Use [device authorization](docs/authentication-and-authorization.md#cli-device-authorization)
for interactive clients. Keep the password and provider challenge in the
browser. Explicitly enable either the built-in Identity approval flow or a
public device client at the trusted service bearer authority. Authorization
still depends on destination admission and operation permissions.

### ADR-20261226-028: Verify installation contexts at each destination

Use a caller-filtered [installation directory](docs/connections.md) and
relative public mounts within the trusted installation URL. Pin each
selection to the installation ID, tenant, environment and destination audit
actor. Require fresh destination admission before use and compare the
expected context on operations. Discovery conveys no resource permissions.
Keep browser-specific origins and server-side delegation profiles private.

### ADR-20261226-027: Attribute manual retries at the destination

Bind a manual preparation retry to the authenticated destination principal
and its access audit event when the attempt starts. Recheck the actor and
permission under the delivery lock. Store the existing issuer-qualified
fingerprint, never a caller-supplied identity or raw claim. The scoped
[journal](docs/resource-storage.md#preparation-history) retains attribution
even if delivery is interrupted or the private audit sink fails.

### ADR-20261226-026: Journal each preparation invocation

Keep the creation event as the idempotency key and allocate a different
[attempt ID](docs/resource-storage.md#preparation-history) for each delivery.
Hold the destination lock across a durable start and a separate result
transaction. Commit successful event completion with the attempt result.
Treat a missing result as unconfirmed. Expose bounded, scoped history with
controlled failure categories and numeric exit codes only.

### ADR-20261226-025: Recover existing creation events through the destination

Limit [lifecycle administration](docs/control-plane-api.md#lifecycle-administration)
to the host assignment and configured handlers. Check completion and authority
at delivery. Keep failed startups closed to workloads and provide a separate
bearer-only recovery host using the same journal.

### ADR-20261226-024: Coordinate assignment creation through SQL Server

Extend ADR-20261226-023 with an opt-in [shared journal](docs/resource-storage.md#shared-coordination).
Use an exclusive SQL session lock per tenant or tenantless environment across
pending and completion writes. Persist the ID before calling external scripts.
Refuse local fallback on coordinator failure to avoid splitting the event
history. Retain the local SQLite default for independent hosts.

### ADR-20261226-023: Register tenant and environment creation durably

Use the first registration per assigned local state root to emit ordered
[creation events](docs/resource-storage.md#creation-events). Persist a stable
event ID before delivery and serialize handlers per tenant. External work
can survive a crash before its completion record, so require idempotent
consumers. Preserve the recurring preparation contract of ADR-20261226-022.

### ADR-20261226-022: Prepare configured assignments at host startup

Allow administrator-owned [preparation executables](docs/resource-storage.md#administrator-preparation)
to reconcile tenant and environment infrastructure before storage allocation.
Configuration establishes membership, so use repeatable startup checks until
a tenant lifecycle exists. Keep commands and privileged provisioning outside
resource definitions and refuse startup when preparation fails.

### ADR-20261226-021: Fail closed on unsafe storage assignments

Enforce private Unix environment directories in the allocator and allow
an administrator to pin the [files root](docs/resource-storage.md#private-mounts)
with a marker. Retain OS and share ACLs as the isolation boundary across
service identities. Never repair permissions or create a missing marker
automatically.

### ADR-20261226-020: Separate object files from the local storage index

Keep SQLite on a local disk while [blob contents](docs/resources/blob-storage.md#operating-the-store)
can use the assigned files root. Write a new immutable version before
publishing the reference transactionally. Pin open reads and retire old
files after commit. This supports a mounted share on a single service host.
Unreferenced files after crashes need separate cleanup.

### ADR-20261226-019: Resolve storage in the destination host

Bind [storage allocation](docs/resource-storage.md) to the host's immutable
tenant and environment or to its environment alone. Give providers purpose-
and resource-specific directories and derive private user storage from the
authenticated issuer and subject. Separate local database state from files
that can live on a mounted share. Retain legacy paths for unconfigured hosts.
Filesystem ACLs and process isolation remain deployment responsibilities.

### ADR-20261226-018: Share Blob Storage across server and local hosts

Use one [storage implementation](docs/resources/blob-storage.md#server-and-local-hosting)
for development and servers. An opt-in Control Plane hosts the same handlers
as the independent service, resolves containers from current declarations
and registrations and owns physical placement. Keep identity secrets in the
runtime and require explicit data grants. Tenant and environment directories
organize persistence without promising filesystem isolation.


### ADR-20261226-017: Bind blob transfers to a trusted service destination

Endpoint metadata can originate in a resource template. Require an independent
trust decision before sending storage credentials. The CLI uses an explicit
URL and storage token. [Resource Manager](docs/resources/blob-storage.md#resource-manager)
uses an exact host-configured destination and scoped grants, or an adapter
bound to the authorized environment. Keep object bytes outside inventory APIs.

### ADR-20261226-016: Register existing blob containers by canonical identity

A [blob container](docs/resources/blob-storage.md#resource-model) is a
storage resource with a service endpoint. Use its service name to derive
the same grant target in every client. Registration and workload references
convey no storage credentials. Keep container membership under service
configuration and avoid destructive side effects when a group is removed.

### ADR-20261226-015: Serve blob content through a dedicated CloudShell API

Applications need addressable objects with independent permissions and
conditional updates. Keep object traffic outside resource inventory and
mountable volumes. Start with a standalone [Blob Storage service](docs/resources/blob-storage.md)
using local SQLite transactions and scoped bearer permissions. Configure
containers at the host until graph provisioning, runtime identity bindings,
UI and launcher contracts are available. Keep the native API independent
of a particular third-party storage protocol.

### ADR-20261226-014: Stage Docker HTTP replicas behind the existing ingress

An in-place replacement can destroy the serving revision before the new
image passes readiness. Allow the destination to reserve a second set of
replica names and probe ports. Keep the previous group available until the
existing Traefik ingress confirms the new route over HTTP. Keep route identity
and slot selection together in the provider's atomic configuration file.
The deployment coordinator continues to own group cleanup. The template
commit and the serving revision can diverge after failed reconciliation.
See [staged Docker replacements](docs/orchestration-and-deployments.md#staged-docker-replacements).

### ADR-20261226-013: Authorize the complete deployment before graph commit

Registration happens after graph commit. Checking only at registration
can allow denied changes to reach providers. Use the destination's complete
registration inventory and graph snapshot to authorize every template target
before planning and again before commit. Preserve registration checks and
keep permission evaluation out of launchers and clients.
Persist [declared groups](docs/persistence.md) with their first durable member
so a valid deployment cannot fail solely because its parent was defined in code.
See [scoped template deployment](docs/resource-templates.md#scoped-template-deployment).

### ADR-20261226-012: Review operator grants in their original scope

Keep the original target and an opaque grant version alongside the private
fingerprints. Authorize cleanup at the destination even when the target
no longer resolves. Recheck the reported reason before removal and distinguish
unknown directory state from confirmed deletion. Preserve older hashes
under [explicit legacy review](docs/authentication-and-authorization.md#operator-assignment-review).

### ADR-20261226-011: Separate UI host administration from destination configuration

The shell owns composition and organization dashboards. The destination
owns shared operational settings and environment metadata. Give each side
independent permissions and built-in roles. Query the destination for
edit capabilities so a split UI cannot substitute its local authority.
Keep the wildcard role for explicitly trusted full administrators.
See [administration boundaries](docs/authentication-and-authorization.md#administration-boundaries).

### ADR-20261226-010: Evaluate operator grants against current resource group membership

Store one assignment per group and subject. Expanding it into individual
grants would miss future members and make independent revocation ambiguous.
Require group-wide authority for delegation. Resolve current registered
membership at the destination, including when the operator cannot browse
the group. See [group operator access](docs/authentication-and-authorization.md#group-operator-access).

### ADR-20261226-009: Separate operator assignments from workload permissions

A destination grants an admitted directory identity read and lifecycle access
on one registered resource. A separate administrative permission prevents a
resource manager or inspector alone from delegating rights. Evaluate the
assignment with the existing claims policy on each decision so revocation
works on a retained session. Keep workload declarations and identity tokens
independent. See [operator access](docs/authentication-and-authorization.md#operator-access).

### ADR-20261226-008: Keep access audits private to the destination

Record privileged operations once at the destination domain boundary. Resource
readers can see ordinary events, so send access evidence to a separate host
sink. Use pseudonymous references and omit directory inputs. Preserve domain
outcomes on storage errors, especially after a mutation has committed. This
best-effort trail cannot guarantee compliance or detect file tampering.
See [access auditing](docs/authentication-and-authorization.md#access-auditing).

### ADR-20261226-007: Separate scoped directory inspection from self access

Require explicit `resources.access.inspect` and resource read or manage
authority before looking up another principal. Check again after directory
I/O. The destination resolves one exact identifier, verifies environment
admission and evaluates the resulting principal independently. Limit group
decisions to group inspectors. [Directory reports](docs/authentication-and-authorization.md#scoped-principal-inspection)
describe current directory grants and make no claim about issued tokens.

### ADR-20261226-006: Explain resource access at the destination

The shell and Control Plane can map the same user to different scopes.
Have the destination explain its own decisions for the current caller and a
readable resource. Use the same claims evaluator for checks and explanations.
Only matched sources cross the boundary. Keep [effective access](docs/authentication-and-authorization.md#effective-resource-access)
separate from declared workload grants and procedure availability. Every
operation still requires its own authorization check.

### ADR-20261226-005: Keep activation outside container app replicas

An HTTP request or queued item must be observable when an app has zero running
workers. Store scaling rules on the app and delegate work counts to the source
resource provider. The local Docker runtime owns the listener, worker readiness
and scale-in. Persist activation intent independently of replica count so that
a Control Plane restart can restore the listener and queue poller even at zero
replicas. Operator Stop clears this intent. Host shutdown preserves it. See [demand-based scaling](docs/resources/container-apps.md#demand-based-scaling).

### ADR-20261226-004: Retire log sessions when mapped grants change

A log stream can wait indefinitely between entries. Watch the caller's
combined role permissions and group scopes from before admission until session
disposal. End the whole [log session](docs/observability.md#log-session-authorization)
on any change to those sets, including additions. A new request must authorize
the complete source selection again. This avoids polling the resource graph
per entry and keeps the existing NDJSON format.

### ADR-20261226-003: Evaluate destination role mappings on configuration reload

A valid delegated login can outlast a local role grant. Evaluate each claims
authorization decision against one current [role mapping](docs/authentication-and-authorization.md#destination-role-changes)
while keeping the authenticated principal, authentication mode, role claim
type and environment admission independent of mapping reloads. A configuration
change must never switch a running authenticated scope to bypass mode.

### ADR-20261226-002: Bind remote log streams to the admitted login

Receiving HTTP headers ends the request phase while the response body can
remain open indefinitely. Link the [stream lifetime](docs/hosting-model.md#delegated-log-streams)
to the environment connection, authentication revision and delegated ticket.
Cancel blocked reads and release paused responses without closing the shared
transport or interrupting other logins. This requires no new wire protocol.

### ADR-20261226-001: Switch environments by ending the admitted circuit

A shell grant can outlive destination membership. Check the destination identity
with the current caller before listing an alternative and again on selection.
After approval, retire the old binding and load inventory at the configured
HTTPS origin. The destination independently authenticates its request and
admits a new circuit. This keeps managers, provider subscriptions and drafts
scoped even when resource IDs overlap. See [environment selection](docs/hosting-model.md#environment-selection).

## 2026-12-15

### ADR-20261215-006: Keep registration drafts within one authorized circuit

A document-wide cache cannot express the lifetime of an admitted session.
Let the user explicitly retain a non-secret wizard model in the circuit when
leaving. Discard, sign-out, lost admission and fresh circuits cannot restore it.
This limits restoration to the same live session and destination. See
[registration drafts](docs/hosting-model.md#registration-drafts).

### ADR-20261215-005: Require explicit runtime adapters for routed views

A UI process may host provider services with its own authority. Resolving those
services by resource ID after remote admission could operate on the wrong host.
Routed views resolve only scoped adapters created from the admitted connection.
Ending the connection cancels the adapter lifetime. Missing capabilities remain
unavailable. Local hosts keep their existing registrations. See
[routed provider views](docs/hosting-model.md#routed-provider-views).

### ADR-20261215-004: Revalidate retained circuits on transport reconnect

A Blazor transport reconnect can publish a fresh principal for the original
sign-in. Retain the environment and its managers only when the server confirms
the same active ticket, shell membership and destination identity. A new
login for the same subject must start a fresh circuit. If verification fails,
dispose the binding and require a reload. This preserves interactive state
across a brief disconnect without allowing a circuit to follow another user
or destination.

### ADR-20261215-003: Bind a split shell origin to one authorized destination

Give each routed environment a stable HTTPS shell origin. Existing absolute
paths, deep links and origin-scoped browser storage then stay with their
destination. A change of origin opens a new document and circuit. This costs
one trusted origin and OIDC callback per environment.

Before exposing scoped managers, check membership and compare the admitted
Control Plane's own tenant and environment IDs with the expected pair.
A missing or mismatched identity blocks the page. A changed sign-in ends the
binding. Keep the existing combined and single-remote registrations available
for hosts that have no route map.

### ADR-20261215-002: Enforce tenant admission at the destination

For an installation using tenant membership, map one authenticated issuer and
stable subject to explicit environment grants within the configured tenant.
Keep provider authentication and credential acquisition in the host, including
directory integrations. The shell filters destinations and checks before
credential acquisition. Each destination checks its own membership snapshot
before resource authorization, even when the shell has stale grants. This
preserves the independent Control Planes in ADR-20261203-001. Local hosts
retain existing behavior unless configured. Live revocation remains open.

### ADR-20261215-001: Publish previews directly to NuGet.org

NuGet.org accepts both stable and explicit preview releases. This supersedes
the feed split in ADR-20260822-001. MyGet capacity no longer gates a release.
Keep the same-version image requirement and verify clean pulls before package
publication. A retry can reuse the three published images when service code
and version are unchanged. Verify the installed CLI against the public image
after NuGet indexing completes.

## 2026-12-10

### ADR-20261210-002: Preserve endpoint ownership when controlling tunnel mappings

Applications own local endpoint contracts; tunnel networks own public exposures
and mappings. Project public URLs on both resources with explicit ownership links.
One tunnel may own several temporary forwarding sessions. Provider-owned start/stop
operations control all its sessions without deleting definitions or stopping target
applications. Session liveness is not application health. Reserved multi-port
hosting remains an explicit adapter limitation. See
[Development tunnels](docs/resources/development-tunnels.md#endpoint-ownership-and-multiple-mappings).

### ADR-20261210-001: Model development tunnels as provider-backed virtual networks

A development tunnel is a network resource. Provider identity selects the vendor
implementation; it is not a second user-visible resource required by creation.
The network owns its public endpoint and standard endpoint mapping, with itself
as the explicit mapping provider. Microsoft Dev Tunnels is the first runtime.
Use shared virtual-network capabilities, reconciliation, endpoint observations,
and API/client projections. Retain the existing type ID and two-resource template
shape for compatibility. Additional providers own their runtime and creation
options. See [Development tunnels](docs/resources/development-tunnels.md#provider-extensibility-and-compatibility).

## 2026-12-03

### ADR-20261203-007: Keep resource-action services alive for the operation

The registered in-process Control Plane executes resource actions in a dedicated
dependency-injection scope, resolved before the first asynchronous suspension
while the caller's authentication context is available. That scope remains alive
through dependency startup and action completion, independently of a WebUI circuit
or HTTP request scope. The caller and operation scope must both authorize the
action before dispatch. Explicit cancellation tokens remain effective. Page
disposal alone does not dispose an operation's services. Resource-change events
are forwarded to the originating manager's current subscribers.

The hosting and startup-recovery contracts still govern host termination and
recovery. The scope lasts only until the action finishes.

### ADR-20261203-006: Author development environment customization through host configuration

Checked-in launchers may configure an environment display name, typed theme
settings, trusted stylesheet/logo assets, and namespaced non-secret extension
settings. The `CloudShell:Environment` configuration belongs to the UI host, not
resource templates or personal preferences. Theme/branding is administrator-owned;
users select only the Light, Dark, or System color scheme within that theme.
The first implementation supports
single-environment hosts without inventing tenant selection or identity.
C# foreground launchers pass this configuration to the host they start; remote
apply does not mutate branding. Future tenant inheritance must bind resolved
presentation to the selected destination. See [Environment customization](docs/environment-customization.md).

### ADR-20261203-005: Keep application development shortcuts contextual and provider-owned

Application endpoint views offer tunnel configuration only for endpoints without
visible configured tunnel mappings, carrying the target into template creation and
optional activation. This is a UI authoring shortcut, not a lifecycle operation.
Rebuild and rebuild-and-restart are domain operations backed by provider execution,
with lifecycle permissions and shared process serialization. Rebuild does not
restart; rebuild-and-restart stops, builds, and starts only on success. Providers
without source-build support must report these operations unavailable. Current
contracts and guide follow-ups live in the application development-loop specification.

### ADR-20261203-004: Make remote shell exposure explicit and access independent of URL lifetime

Development exposure configuration has independent URL lifetime, activation, and
access choices. Launcher host builders and UI must expose the same choices:
temporary or reserved/persistent URL, on-demand or startup activation, and
restricted/authenticated or explicitly public/anonymous access. Internet reachability
(`ResourceExposureScope.Public`) does not imply anonymous authorization. Restricted
access is the default; attached reservations must report their effective access
policy rather than assuming a new configuration overrides provider policy.

The CloudShell WebUI is an opt-in tunnel target for local remote management using
the same exposure/provider contracts. Resolve its bound endpoint after readiness,
retain application authentication and permissions, and stop its session with the
execution host. Split hosting must not implicitly expose the Control Plane alongside
the WebUI. Host authentication, callback handling, and Blazor connectivity must be
verified for each host/identity-provider setup before relying on remote management.
The local combined-host target and startup configuration are implemented; live
external-browser verification remains tracked in the development tunnels proposal.

### ADR-20261203-003: Separate public URL intent from exposure activation

Launcher builders and Resource Manager UI must offer the same explicit choice:
a temporary provider-assigned URL or a reserved/persistent URL identified by the
provider's reservation or requested name. A reservation is not necessarily a
literal URL; providers resolve the actual public address. URL choice is independent
of when an exposure activates: on demand or when CloudShell launches. A saved
configuration can request a fresh temporary URL at each activation.

Stopping an exposure preserves a reservation. Distinguish CloudShell-owned
reservations from attached provider identities before implementing creation or
deletion. Providers advertise supported modes; unsupported reserved URL intent
must fail validation rather than silently fall back to a temporary URL. URL/access
choices are implemented in launcher helpers and UI creation; reserved mode currently
attaches to an externally managed reservation. Owned reservation creation and general
startup activation remain in the development tunnels proposal.

### ADR-20261203-002: Model development tunnels as shared endpoint exposure

Development tunnels use network-owned endpoint mappings and a replaceable provider
resource. Microsoft Dev Tunnels is the first planned implementation. The Control
Plane coordinates provider-owned runtime execution and projects observed public
addresses; launchers declare the same resource graph and never own tunnel sessions
independently of their selected host.

Launcher host builders must support provider and exposure configuration across
languages. Tunnel-backed mappings can participate in resource service discovery
through explicit endpoint/topology selection. Existing local references keep their
local resolution behavior. Discovery locates addresses and does not grant tunnel
or application access; public reachability and anonymous access remain separate.
Runtime URL changes must invalidate observations, with explicit restart/reconcile
requirements for consumers using startup environment configuration.

The first runtime slice uses temporary CLI sessions and observes process liveness.
Authoritative relay health, dedicated management UI, provider lifecycle actions,
and non-C# convenience builders remain deferred and explicitly tracked in the
roadmap. Generic definitions retain the shared cross-language contract.

See the
[development tunnels proposal](docs/proposals/networking/development-tunnels.md)
for delivery, runtime lifecycle, provider parity, and remaining contract decisions.

### ADR-20261203-001: Give each tenant environment its own Control Plane

A tenant may own several named environments; each environment has its own Control
Plane and independent data/runtime ownership. The simplest installation has one
tenant and one environment. The UI environment selector chooses a destination
Control Plane, not a partition inside a shared Control Plane. Stable user identity
and explicit tenant membership remain separate from mutable email addresses;
each destination enforces access. Multi-environment switching is not implemented
yet. See the [tenant environments proposal](docs/proposals/core/tenant-environments.md)
for connection isolation, navigation protection, and migration work.

Connections are owned, destination-bound client bundles. They never mutate the
default Control Plane options or another caller's connection. Host-owned scoped
access resolution precedes creation; the destination still authorizes operations.
The shared HTTP transport has no cookie state and does not follow redirects.
All domain-manager projections and environment settings travel through the same
bundle. UI selection and tenant access policy remain separate implementation work.

## 2026-12-02

### ADR-20261202-010: Separate user tags from system-owned discovery labels

User tags are resource-specific organizational metadata. System labels project
authoritative ownership and placement and have no generic write operation.
Registration owns persistent tag overrides; declarations own transient tags.
Templates, builders, APIs and UI carry the same tag map. Instance/environment
labels provide portable container discovery without inventing Compose projects
or pods. Existing container names remain stable until safe legacy discovery is
available. See [Resource metadata](docs/resource-metadata.md).

### ADR-20261202-009: Recover persisted lifecycle intent only through safe runtimes

Startup recovery is opt-in. Accepted lifecycle intent is persisted independently
of observed runtime state. Explicit Stop wins over automatic dependency startup.
Providers must opt into ownership-safe replay; unsupported runtimes are reported
rather than launched. Startup is bounded and reuses the ordinary lifecycle path.
See [Automatic startup recovery](docs/resources/process-supervision.md#automatic-startup-recovery).

### ADR-20261202-008: Fence durable process adoption with local ownership journals

Built-in process runtimes may opt into one private, persistent local ownership
directory. Per-resource exclusive locks fence competing controllers; flushed,
atomically replaced journals record launch phase and PID/start-time identities
before recovery can adopt survivors. Ambiguous launches and unverifiable identities
block replacement rather than guessing that no workload exists. Retry budgets
survive adoption. Replica units rebuild only their in-host proxy after verifying
survivors and readiness. Commands and secrets are never persisted in the journal.
This is operation-driven same-machine reconciliation, not boot inventory replay,
distributed leasing, OS containment, attachment recovery or detached shutdown.

See [Durable reconciliation](docs/resources/process-supervision.md#durable-same-machine-reconciliation).

### ADR-20261202-007: Supervise local-process replicas and proxy as one unit

The local-container process adapter owns a replica set plus ingress proxy per
application. Lifecycle operations serialize per application; unexpected exit of
any member triggers bounded, opt-in recovery of the whole unit. Proxy binding and
replica readiness gate Running. Startup request cancellation is separate from
proxy lifetime. Cleanup must finish before replacement, and failed cleanup retains
ownership. This is in-memory supervision, not rolling availability or durable host
reconciliation. The shared process supervision options remain host policy.

See [Process supervision](docs/resources/process-supervision.md#local-container-replica-and-proxy-runtime).

### ADR-20261202-006: Share supervision across owned process adapters

Language and process-backed platform service adapters share serialized lifecycle
ownership, opt-in bounded exit recovery and host shutdown cleanup. Provider
command construction, output and readiness remain provider-owned. Recovery policy
is host configuration and does not create another resource lifecycle API. Generic
executable policy retains its existing public options. Replica/proxy runtimes and
container-host supervision remain separate adapters requiring explicit parity.

See [Process supervision](docs/resources/process-supervision.md).

### ADR-20261202-005: Bound executable recovery and keep runtime ownership explicit

Generic executable lifecycle operations serialize per resource and retain ownership
until observed exit. Automatic crash recovery is opt-in host policy with a finite
retry budget; Stop cancels recovery. Host shutdown stops owned workloads before
service disposal. Runtime handles, exit observations and retry counts are not
persisted desired state. This adapter does not claim detached rediscovery or OS
process containment. See [executable applications](docs/resources/executable-applications.md).

### ADR-20261202-004: Make process filesystem attachments explicit and writable-only

Trusted local executable workloads may opt into filesystem-link volume
attachments. Targets remain inside an explicit working directory and never
replace existing content. Leases own only created links, not backing data.
Read-only intent must be enforced by an adapter and is rejected by this one;
filesystem links are not an isolation boundary. Production hosts choose OS
identities, permissions and supervision explicitly. See the
[process attachment contract](docs/resources/storage-and-volumes.md#local-process-attachments).

### ADR-20261202-003: Bind infrastructure runtime operations to host-owned configuration

Identity setup declarations select a host-attached identity provider; they do not
create backend credentials or redirect setup to arbitrary providers. The shared
runtime adapter uses a scoped provider-neutral coordinator and preserves the
identity-provisioning permission at the resource action boundary. Provider-native
setup remains extensible and must be safe to retry.

Local filesystem volume attachments execute where the storage exists. Container
runtimes preserve read-only intent and reject remote host-local attachment instead
of assuming that identical paths imply shared storage. Mount permissions apply to
the volume as well as workload action permissions. Production remote storage and
local-process mounting require explicit adapters; registration never implies
those capabilities. See [identity runtime](docs/authentication-and-authorization.md#graph-identity-setup-runtime)
and [volume attachment](docs/resources/storage-and-volumes.md#local-container-application-attachments).

### ADR-20261202-002: Keep implicit container host settings in the Control Plane

Default host settings are shared Control Plane configuration, not personal shell
preferences. A domain manager exposes persisted overrides and effective values,
with host configuration taking precedence. Runtime adapters consume the same
settings while explicit host resources remain independent. The settings UI uses
the manager locally or through its remote API adapter. Permissions, validation,
and active-dependent checks apply at the manager boundary. See
[Container Hosts](docs/resources/container-hosts.md#default-host-settings).


### ADR-20261202-001: Infer remote Docker port publication defaults

Non-loopback SSH/TCP/HTTP(S) Docker endpoints default published ports to all
IPv4 interfaces (`0.0.0.0`), or all IPv6 interfaces (`::`) for IPv6 literals.
Local sockets, loopback endpoints, and unknown transports retain local bindings.
Explicit port bind addresses always win, independently of service hostname
overrides. This supersedes the loopback-only publication default in
ADR-20261129-001. The shared provider connectivity resolver applies the rule to
configured hosts and Docker CLI endpoint discovery; firewall and routing remain
administrator-owned. Existing containers require recreation to change bindings.
See [Container Hosts](docs/resources/container-hosts.md#docker-service-connectivity).

## 2026-11-29

### ADR-20261129-001: Separate Docker service addresses from port bindings

The selected host controls Docker command transport. Its service hostname and
publish address are independent settings so that direct connections and tunnels
can use the same resource templates. Network endpoints may supply a hostname
default. Publication stays on loopback until an administrator or host author
chooses another interface. See [Container Hosts](docs/resources/container-hosts.md#docker-service-connectivity).

## 2026-11-26

### ADR-20261126-004: Provider-composed registration wizards and transient drafts

The Add Resource gallery groups existing type contributions by resource class.
Provider registration components compose the shared Fluent wizard with their own
steps and typed, explicitly non-secret draft models. Drafts are cached only in
browser-document memory, with no new domain entity, API, or server persistence.
The Control Plane retains creation validation and authorization. See
[Extension authoring](docs/extensions.md#resource-registration-gallery-and-wizards).

### ADR-20261126-003: Locally hosted structured JSON editor

The shared UI component library wraps Monaco through BlazorMonaco for editable
and read-only JSON. Assets are served by the host and loaded on demand, with
no CDN dependency or remote schema fetching. Theme synchronization and editor
lifetime belong to the UI component; provider validation and authorization stay
at the operation boundary. Plain text is the fallback when assets fail to load.
See [System design guidelines](docs/system-design-guidelines.md#structured-json-editors).

### ADR-20261126-002: Shared panel surface language

CloudShell panels use rounded backgrounds without decorative heading dividers.
Light mode relies on soft shadows and faint borders to distinguish white panels
on the default content background, shared by dashboards and other panes. Dark mode retains
contrasting surface colors and visually borderless panels. This is shared across
the shell and extension UI, rather than a dashboard-only treatment. Common
panels and composed dashboard widgets use the same theme-derived surface,
radius, and shadow tokens. Functional outlines and accessibility indicators
remain distinct. See [System design guidelines](docs/system-design-guidelines.md).


### ADR-20261126-001: Resource operations workspace with composed dashboards

Resources is the default developer/operator surface. It starts with a full
inventory; selecting a resource narrows that list beside its dashboard and
standard or custom operational panes. Ordinary shell navigation and standalone
Observability remain independent. Resource configuration forms retain their
editing workflows while operational content moves into workspace panes.
The inventory represents provider parent/child relationships as nested resources,
while Control Plane Resource Groups are an optional sectioning mode. Neither
presentation changes ownership, dependencies, or authorization.

Dashboards compose ordinary CoreShell sections and receive a Resource Manager
UI scope context. There is one system dashboard and one dashboard per resource.
Type/host defaults are overridden by per-resource organization layouts, then
personal layouts. These are presentation preferences, not resource definitions
or provider configuration. Organization writes require `shell.configure`; the
initial shared store is UI-host-local and replaceable for multi-instance hosts.

See [Operations workspace](docs/operations-workspace.md) for contracts,
routes, storage, provider parity, and current limits. Detailed provider tools
remain panes; overview widgets summarize their important information.

## 2026-08-22

### ADR-20260822-002: Separate Control Plane distribution, instance, endpoint, and execution ownership

CloudShell's target architecture distinguishes a **Control Plane
distribution**, a running **Control Plane instance**, and the **Control Plane
endpoint** through which clients use its Web API. A distribution always
contains the Control Plane and may optionally include the CloudShell UI. It may
be packaged as an executable, service, container image, or another deployable
form without changing the client contract.

The CLI receives a `ResourceTemplate`; a programmatic Launcher produces one.
Either can launch a compatible distribution, wait for its Control Plane
endpoint, and apply the template through the Control Plane API. They may also
apply to an already-running endpoint. Other than retaining a lifetime handle
when they launch an application-scoped instance, clients do not need to know
how the distribution is hosted.

A Control Plane instance can run as a separate service, remain lifetime-bound
to a CLI or Launcher, or run as a resident service supervised by a future
CloudShell daemon. External service managers and remote deployments remain
valid alternatives. These execution choices do not create parallel Control
Plane, Resource Manager, or `ResourceTemplate` contracts.

This is architectural direction, not a claim that the current recorded
PID/state-file daemon commands implement the future system-service boundary.
The daemon protocol, durable instance configuration, service installation,
recovery, upgrade behavior, instance cardinality, and declaration-source
ownership require later focused proposals. See
[Control Plane execution model](docs/future/control-plane-execution-model.md).

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260822-001: Publish built-in service images to one GHCR repository before packages

CloudShell publishes the Configuration Store, Secrets Vault, and Device
Registry images to the single `ghcr.io/marinasundstrom/cloudshell` repository.
Immutable tags combine the service and release version, for example
`configuration-store-0.1.0-preview.5`. The CLI's bundled host embeds all three
exact references at pack time, so a CLI package and its runtime services cannot
silently select different versions. `latest` is not published or consumed.

For an explicit preview publication, verified NuGet artifacts are the release
input, GHCR image publication and clean-pull verification must complete before
MyGet publication, and the installed MyGet CLI must start an affected resource
with the expected GHCR image. NuGet.org is the stable release channel; MyGet is
the development-build feed. The existing `marinasundstrom/cloudshell` Docker
Hub repository is reserved as a possible mirror of the same tags rather than a
second primary release source.

Local development may use the same service-qualified tag convention in the
local Docker image store or a loopback OCI registry. Host configuration can
override the embedded references, but resource templates remain independent of
the selected registry and runtime realization.

Related changes: [Changelog](CHANGELOG.md).

## 2026-08-14

### ADR-20260814-001: Realize released built-in services from versioned container images

Configuration Store, Secrets Vault, and Device Registry keep stable CloudShell
resource types while their backing runtime becomes a host-profile decision.
Source builds of `CloudShell.LocalDevelopmentHost` default to service processes
so CloudShell contributors retain the direct edit/build/debug loop. The host
bundled in the `CloudShell.Cli` tool defaults to OCI images because an installed
tool does not carry or compile the service projects.

Process and container adapters must consume the same provider-owned definition,
resource ID, endpoint, authentication, seed, and enrollment configuration. The
adapter changes how that configuration reaches the service: process arguments
and environment plus a host path, or container environment, published ports,
and a read-only definition mount. Runtime mode is not serialized into the
resource template and does not create parallel resource types.

Container lifecycle uses the owner-scoped typed `IContainerHostRuntime`
boundary from ADR-20260813-003. Official images will be published with the same
immutable version as the CLI/NuGet release; release workflows must not use
`latest`. Registry publication and multi-architecture release verification are
separate release-workflow slices after local image and lifecycle proof.

Related changes: [Changelog](CHANGELOG.md).

## 2026-08-13

### ADR-20260813-004: Ship the CLI and default development host as one foreground tool

The first installed local-development experience is a file-based app host:
`cloudshell run` discovers `cloudshell.yaml`, starts
`CloudShell.LocalDevelopmentHost` in the foreground, waits for its Control
Plane, applies the YAML `ResourceTemplate`, prints the host URL, and remains
attached until the terminal process is interrupted. Host output stays on the
invoking terminal, and termination is forwarded to the host process tree.

`CloudShell.Cli` is a .NET tool package that contains the published default
development-host payload. The CLI and host therefore have one package version
and cannot drift independently in the normal installed path. A custom host
project remains an explicit option for teams that compose their own providers,
authentication, persistence, or UI extensions.

The `run` lifecycle is project-local and has no daemon, attach, reuse, or
background mode. Existing daemon commands remain separate operational and
compatibility surfaces; they are not part of this MVP gesture. Language
launchers can later replace YAML as the primary authoring convenience while
preserving the same foreground host ownership and ResourceTemplate/Control
Plane boundary.

This changes the delivery order described by ADR-20260703-002 and the daemon-
first distribution wording in ADR-20260701-003: YAML plus the installed
foreground tool is the supported bridge until launcher packages provide the
same default experience. It does not make the CLI a Control Plane or move
provider validation out of the launched host.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260813-001: Dispatch container-host runtime commands through explicit provider adapters

Container hosts are placement and control boundaries, not aliases for Docker
Engine. A `ContainerHostDescriptor` identifies the host family and its stable,
non-secret connection facts. Provider-owned runtime integration must then
select an explicit adapter for that host family before dispatching commands or
API calls. CloudShell must not route an unknown or provider-native host through
Docker merely because existing runtime consumers currently produce Docker CLI
arguments.

OCI compatibility is the portability baseline for images and related artifact
metadata; it is not a common container-host management protocol. CloudShell
can therefore keep image references and image-backed workload intent portable
without assuming common lifecycle commands, inspection output, networking,
volumes, build behavior, logging, or readiness semantics across host families.

The shared command path therefore resolves `IContainerHostCommandAdapter`
implementations. Docker and Podman have explicit adapters for their currently
supported command surfaces. Apple Container has a built-in adapter for the
image-backed, single-replica container-app acceptance path: lifecycle command
shape, state/label inspection, logs, loopback port publication, and cleanup.
WSL Container is a first-class `ContainerHostKind` and programmatic authoring
target, but remains unavailable for runtime dispatch until its
provider-specific adapter owns argument shape, output/state interpretation,
readiness, and unsupported-operation diagnostics. Missing adapters are
expected availability failures, not fallback conditions.

This boundary is intentionally allowed to break pre-release command and
provider APIs. Provider-native lifecycle, image, network, storage, logs, and
monitoring behavior should converge on typed runtime operations rather than
preserving Docker-shaped compatibility aliases. Host credentials, WSLC session
configuration, Apple runtime service state, and other provider-native details
remain provider-owned and must not leak into platform registration state.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260813-003: Use owner-scoped typed operations for common container-host behavior

Common runtime behavior is expressed as typed container, network, port,
mount, log, execution, and inspection operations before a provider maps it to
its native interface. The typed contract is the shared semantic boundary;
Docker-compatible command arguments are an internal adapter detail and are not
the contract consumed by application, log, replica, or networking providers.

Every managed runtime container carries the stable owning CloudShell resource
ID and is addressed through an owner-scoped handle. Inspection verifies that
identity before returning a managed observation. Network attachments are
normalized to provider-reported IPv4/IPv6 endpoints so routing and service
communication can use observed endpoints where provider DNS semantics differ.
Docker and Podman may retain native network aliases as an optimization; Apple
Container custom networks use inspected IP endpoints because bare-name DNS is
not currently available there.

This contract covers only behavior proved across Docker/Podman-compatible and
Apple command surfaces. Provider-specific builds, statistics, privileged host
integration, and richer networking remain focused capabilities rather than
being forced into an artificial lowest common denominator.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260813-002: Keep portable endpoint intent separate from host-native networking

Applications declare endpoint, exposure, and service-connectivity intent.
Container-host providers translate that intent into their native network,
publish, discovery, and inspection facilities. OCI image compatibility does
not make those networking facilities portable, so shared application and
orchestration contracts must not expose Docker network aliases, Apple vmnet
details, WSL forwarding commands, or provider-specific DNS configuration.

CloudShell owns network resources that it creates inside a selected container
host, loopback port publication requested by an application, runtime endpoint
discovery needed for CloudShell-owned routing, bounded reconciliation, cleanup,
and actionable capability/readiness diagnostics. CloudShell must isolate and
name those resources within its own scope and avoid changing machine-wide
network policy implicitly.

The machine administrator owns installing and enabling the runtime, privileged
DNS or packet-filter integration, firewall policy, routes beyond the local
machine, and organizational network policy. Provider setup may diagnose and
document those prerequisites, but ordinary application lifecycle operations
must not prompt for elevation or silently install privileged host networking.
The first Apple Container acceptance path therefore uses an isolated
CloudShell-created network plus an explicitly published loopback port. Reverse
container-to-host access and multi-replica/service discovery remain capability
slices because Apple Container currently requires administrator-created local
DNS integration for host services and does not provide bare-name DNS on custom
networks.

Related changes: [Changelog](CHANGELOG.md).

## 2026-08-08

### ADR-20260808-001: Combine logs through Control Plane-owned sessions

Combined log views and integrations use an operation-scoped `ILogSession`
opened through `ILogManager`. The Control Plane resolves and authorizes the
selected catalogued sources, owns their provider-created
`ILogSourceSession` instances, merges bounded reads, fans in live-capable
streams with bounded buffering, and disposes the underlying readers with the
consumer session. Each result is a `LogSessionEntry` envelope containing the
stable source ID and the provider's `LogEntry`.

Sessions are also the only public access path for a single source. The legacy
direct read/stream manager methods and source-specific HTTP entry/stream routes
are removed. `ILogProvider` opens a resolved `LogSource` as an
`ILogSourceSession`; this permits process buffers, file tails, container
runtimes, remote collectors, and future source implementations without adding
provider-specific operations to `ILogManager`.

The Control Plane owns cataloguing, authorization, session lifetime, and
bounded fan-in only. It does not ingest, record, persist, rotate, or retain
provider logs. The provider or external logging backend remains the log data
plane and may share physical readers or perform aggregation itself. This keeps
the default local implementation lightweight while allowing scalable backends
behind the same API.

The built-in file provider follows the same boundary: resources declare an
absolute file source, the Control Plane host explicitly allowlists readable
roots, and the provider performs bounded snapshot/tail I/O while rejecting
paths outside policy and symlink/reparse traversal. File creation, writes,
flushes, rotation, and retention remain owned by the producing resource or its
logging framework.

A combined view is not registered as a synthetic `LogSource`, and the WebUI
must not own one subscription per provider source. The HTTP API projects the
same operation-scoped session as source-selected snapshot and NDJSON stream
routes, so Resource Manager, extensions, CLIs, and remote clients share one
integration contract. This provides Aspire-parity for all-resource console log
following while preserving CloudShell's provider-neutral, authorized, split-
host Control Plane architecture.

Related changes: [Changelog](CHANGELOG.md).

## 2026-07-11

### ADR-20260711-001: Treat uploaded workload inputs as provider-interpreted deployment artifacts

CloudShell should model UI-provided workload bytes as deployment artifacts,
not as generic source paths, mounted volumes, or provider-neutral application
source layouts. The Control Plane owns artifact upload sessions, configured
artifact storage, stable artifact revision identity, size/hash validation, and
safe handoff to resource definitions. The resource provider owns what the
artifact means for its resource type, including package layout, build or run
behavior, materialization, diagnostics, and whether a new revision requires
restart or deployment.

The package container format, such as `zip` or `tar.gz`, is distinct from the
provider-owned artifact layout. For example, a .NET web app provider may accept
one ZIP containing already published output and another ZIP containing a source
project directory. The provider validates the selected layout: published
output validation checks runnable application output, while source-project
validation checks project files and any provider-supported build requirements.
Resource type providers announce the artifact layouts they support for each
resource type so Resource Manager can offer the right upload choices instead of
hard-coding provider package semantics in the shell.
For the first API slice, the configured Control Plane host artifact store is
the direct upload target; future transfer modes can pull from other artifact
sources into a supported host target without changing the provider-owned
revision validation boundary.
HTTP artifact operations are scoped under
`/resources/{resourceId}/artifacts/...` so the API and Resource Manager UI treat
uploaded bytes as owned by the resource being created or edited. The current
contract names use deployment-artifact terminology; a later rename may call the
broader resource-owned concept resource artifacts.

Resource types may support both local-source mode and deployment-artifact
mode, but a single resource definition chooses one mode. Local-source mode is
for local development and trusted host-path automation where the runtime host
can read a project, script, Dockerfile, or other local path. Deployment-artifact
mode is the normal Resource Manager create/edit path for hosted or team-owned
environments: the Control Plane host writes uploaded package bytes to its
configured artifact store, and resource definitions keep only an accepted
artifact/data-folder allocation flag and optional accepted artifact revision
reference rather than the store path. An artifact-mode resource may be created
before its first artifact is uploaded, but it cannot run until a valid artifact
has been accepted in the host-managed artifact folder. Future source modes can
describe where a host should download or pull artifacts from before importing
them into a supported host target. Host-readable local paths must be accepted
only when the target host advertises local-development mode or the actor has
explicit host-path authoring permission.

The first implementation introduces a disabled-by-default deployment artifact
store configuration, a filesystem-backed store contract, provider validation
hooks, provider-announced artifact layout descriptors, and resource-scoped HTTP
upload APIs. Resource Manager-created artifact resources are marked as
Resource Manager-owned so they can accept replacement uploads; launcher-authored
and host graph-builder resources keep source and path settings read-only in
Resource Manager. Provider materialization remains a follow-up slice.

## 2026-07-05

### ADR-20260705-002: Resolve developer credentials from a shared CloudShell profile

CloudShell should give local tools and language SDKs a consistent credential
resolution story instead of treating C#, TypeScript, Java, and future clients as
separate credential ecosystems. The shared developer profile lives in
`~/.cloudshell/config.json` by default, can be redirected with
`CLOUDSHELL_CONFIG_DIR`, and can select a profile with `CLOUDSHELL_PROFILE`.
Profiles can name a Control Plane target, environment, and credential source.

The first supported credential source is `staticBearer`, either inline for
short-lived tests or in a relative token file. This is intentionally a minimal
contract for local development and SDK parity, not a complete login system.
Token material remains credential material and must not be written into resource
attributes, logs, Resource Manager projections, or source-controlled samples.
OS secure-store integration, refreshable credentials, login/profile update,
logout behavior, and provider-specific brokers remain future work.

`DefaultCloudShellResourceCredential` should try workload-injected
`CLOUDSHELL_IDENTITY_*` credentials before the local profile. That precedence
keeps CloudShell-started resources bound to their assigned resource identity
while still allowing ordinary local tools and remote Control Plane clients to
use the active developer profile when no workload identity is injected.

### ADR-20260705-001: Keep event transport separate from device management and operation queues

CloudShell should offer managed event transport as an `event.broker` service
resource instead of folding broker protocols into Device Registry or copying a
provider-specific IoT product boundary. Device Registry owns device identity,
enrollment, trust, desired state, reported state, last-seen metadata,
capabilities, and lifecycle. Event Broker transports and can retain event facts
such as telemetry, sensor readings, device check-ins, lifecycle events, and
audit events. A future Service Bus or operation-queue resource should deliver
work or commands that have intended recipients, acknowledgement, retries, and
completion tracking.

This keeps CloudShell consistent across protocols and providers when an
environment chooses the CloudShell-managed event path. MQTT, HTTP, AMQP, Kafka,
Azure Event Hubs, NATS, or other transports can implement or project the same
event-broker concept without changing the device management model. Device apps
and specialized device clients may still connect to custom brokers or
device-specific endpoints outside this resource when needed. Event Broker can
feed CloudShell observability and future OpenTelemetry integration, but
observability remains the query, correlation, and storage surface for logs,
traces, metrics, and telemetry.

The first implementation validates declared protocol endpoints, accepts the
resource definition, exposes a C# `AddEventBroker(...)` builder, projects
endpoints into Resource Manager, and provides a built-in local HTTP retained
event log. Publishers append immutable events to named streams, and consumers
query retained events by sequence number through a separate `EventBrokerClient`.
The retained event HTTP API requires CloudShell bearer tokens with broker
publish or read resource permission claims. Broker-native permission
reconciliation, live subscriptions, telemetry ingestion, Device Registry broker
bridging, MQTT broker runtime, retention policy controls, and operation queues
remain future work.

## 2026-07-04

### ADR-20260704-002: Treat enrolled devices as device identities backed by a Device Registry

CloudShell should model IoT onboarding through a `iot.device-registry`
service resource that owns enrollment policy, trusted factory certificate
references, registry lifecycle, and registry-owned device metadata. An
enrolled device establishes a `deviceIdentity` principal category. Device
identity credentials can use the same built-in authority mechanics as app and
resource identities for the first implementation, but the principal category
must remain distinct so access control, API projection, diagnostics, and future
Resource Manager views can tell device identities apart from application
resource identities.

The Device Registry service owns a separate device database for enrolled
device metadata. Device identities are provisioned into the built-in identity
provider boundary for now so devices can obtain CloudShell-compatible client
credentials and later access selected services through normal resource
permission grants. The enrollment profile is the provisioning policy for
device identities: it decides which devices may enroll and which resource
access grants the resulting device principal receives. Profiles distinguish
individual enrollment from group enrollment so CloudShell can later expose
per-device and criteria-based enrollment management without changing the
device principal contract. Enrollment must require provider-owned proof before
credentials are issued; the first implementation uses a service-configured
enrollment token while certificate-backed proof remains future work. Device
presence is registry-owned metadata: enrollment and explicit heartbeat update
`lastSeenAt`, while revocation marks the device record revoked and disables
future built-in token issuance for that device credential. Removing a device
record is a cleanup operation that also unregisters the built-in device
identity client, while revocation remains the explicit audit-friendly denial
state. Projecting enrolled devices as CloudShell resources, resolving factory
certificates for proof validation, credential rotation, per-application
identities, and provider-backed identity systems remain future work.

### ADR-20260704-001: Model certificates as typed vault-backed references

Certificates should be modeled as typed references to provider-owned vault
data, not as generic string secrets in resource declarations. A
`CertificateReference` identifies the vault resource, certificate name, and
optional version. The built-in Secrets Vault may store the sensitive
certificate payload beside other secret material, but resource declarations,
resource projections, templates, logs, and generated UI must preserve the
certificate-specific reference shape and must not expose the payload.

This follows the useful part of Azure Key Vault's split between certificates
and sensitive backing material without copying Azure's object model wholesale.
CloudShell keeps the portable domain concept at the resource boundary:
resources that expect TLS or certificate input should ask for
`CertificateReference`, while vault providers own storage, metadata,
resolution, and future rotation or issuance behavior.

The first implementation supports create-only certificate seed values on
`secrets.vault`, protected certificate reads through the Secrets Vault service,
safe certificate metadata, and cross-language launcher authoring. TLS listener
bindings, ACME/issuer workflows, certificate renewal, revocation, and
provider-native non-exportable key handles remain future work.

## 2026-07-03

### ADR-20260703-001: Group language launchers under Launchers

Language-specific launcher packages should live under the top-level
`Launchers/` folder. Launchers are not runtime service clients; they define a
ResourceTemplate and apply it to a local, separate, or remote CloudShell host
profile through the CLI or Control Plane API. Runtime service clients remain
under `sdk/` because they run inside workloads after CloudShell starts them.

The C# launcher package lives under `Launchers/CSharp`, the TypeScript
launcher package lives under `Launchers/TypeScript`, and the experimental Java
launcher package lives under `Launchers/Java`. This supersedes
ADR-20260702-004's sample-local Java staging decision by moving the first
Java-native ResourceTemplate builders into an experimental Java launcher
package while keeping Java runtime service clients separate.

### ADR-20260703-002: Use consistent launcher lifecycle verbs across languages

Launcher packages and samples should expose the same lifecycle concepts across
C#, TypeScript, Java, and future language integrations while allowing each API
to feel idiomatic in its language. `template` or `toJson` emits the
ResourceTemplate without applying it. `apply` targets an already-running
Control Plane. `start` may start or reuse a daemon-style local host before
applying the template. `run` owns a foreground host process, applies the
template after the Control Plane is ready, and keeps the host tied to the
launcher command lifetime.

Running a launcher project without an explicit verb should converge on the
foreground `run` behavior. The default developer experience should be a live
local development host with the launcher template applied, followed by console
output that includes the local host address. Template emission remains an
explicit inspection/export command, not the default action for a launcher
project.

Launchers should be executable programs that can launch the local development
host and apply their resource template without requiring the CloudShell CLI or
sample shell scripts for the normal local path. The CLI remains important for
advanced automation, daemon management, hosted or remote Control Plane
instances, and operational workflows, but it should not be the primary
developer gesture for running a launcher project.

The default launcher run is project-contained. It should use project-local host
configuration, generated templates, data directories, process state, and other
local artifacts unless the user explicitly configures another location. It
must not mutate or rely on a global daemon. Daemon behavior can evolve
separately as an explicit automation or hosting scenario.

Launcher projects should also be able to own host-profile configuration, such
as persistence, authentication, provider runtime paths, ports, and
`CloudShell:DataDirectory`, through appsettings-style configuration that is
delegated to the local development host before it starts. Those settings
configure the host that accepts the resource template; they are not part of
the resource template itself.

The consistent behavior matters more than copying syntax. C# can use records
and async methods, TypeScript can use promises and object-literal options, and
Java can use fluent option classes and ordinary methods.

### ADR-20260703-003: Model RabbitMQ as a managed broker resource before broker-native UI

RabbitMQ should be modeled as a managed service resource, `application.rabbitmq`,
instead of as a generic container application. The first local-development
provider may use the `rabbitmq:3-management` container image behind the
provider boundary, but the projected CloudShell resource is the broker
service: identity, AMQP and management endpoints, lifecycle actions, optional
storage attachment, generated details, and Control Plane API projection.

RabbitMQ-native state such as virtual hosts, users, permissions, queues,
exchanges, bindings, policies, federation, shovel, and cluster settings should
remain broker/provider-owned until CloudShell deliberately models a portable
subset. Resource Manager should initially expose generated details and a
management endpoint rather than attempting to recreate the full RabbitMQ
management experience. Specialized broker configuration UI can be added later
for CloudShell-owned workflows as the resource model becomes more complex.

Credentials for the local bootstrap user are provider-owned runtime
configuration and must not be projected through resource attributes, templates,
logs, diagnostics, or generated UI.

Built-in service resources such as RabbitMQ and SQL Server should mature
toward the same parity expectations as other managed environment services:
resource identity support, explicit grants and permission reconciliation,
auditable resource actions and provider operations, safe diagnostic/resource
events, and generated UI that distinguishes requested access from effective
provider state. Those concerns are intentionally deferred from the first
RabbitMQ implementation slice, but they are part of the resource's required
management story rather than optional polish.

## 2026-07-02

### ADR-20260702-003: Scope implicit local Docker container-app materialization by host instance

Implicit local Docker container-app materialization must not use only the
CloudShell resource ID when choosing Docker container names, network aliases,
or ingress configuration directories. Docker names are daemon-global, while
CloudShell resource IDs are stable inside a managed environment. Two local
hosts, a sample smoke test, or a restarted instance can legitimately contain
the same container app resource ID and must not accidentally inspect, reuse,
stop, or route through each other's Docker containers.

The local Docker container-app runtime therefore scopes implicit
materialization names to the running CloudShell host instance. The scope can be
configured explicitly with `CloudShell:RuntimeNameScope`; otherwise the runtime
derives a short deterministic scope from the host endpoint and content root
when available. Scoped names must also remain valid Docker DNS labels, so the
runtime may compact long service names with a deterministic hash. The scope is
an implementation detail of local Docker materialization. It does not change
the stable container app resource ID, runtime replica resource IDs, deployment
identity, telemetry scope resource ID, or user-facing resource model.

Explicit runtime definitions that override Docker names remain supported for
migration and specialized hosts, but such names are caller-owned and can still
collide if reused across host instances.

### ADR-20260702-004: Keep Java app-host builders sample-local until a dedicated Java launcher SDK

Superseded by ADR-20260703-001 for the package location and Java launcher
builder staging. The Java-native API guidance remains current.

Java launcher authoring should feel native to Java instead of copying C#
extension-method patterns directly. The stable cross-language boundary remains
the CloudShell `ResourceTemplate`, resource type IDs, references, endpoint
requests, metadata, and CLI apply/start flow. The first Java launcher sample
therefore keeps its fluent ResourceTemplate builder classes inside
`samples/JavaAppHost` as prototype code.

CloudShell may introduce a dedicated Java app-host authoring package after the
Java shape is proven across more scenarios. That package should own Java
ResourceTemplate authoring and launcher/CLI integration. It should stay
separate from the Java runtime service-client SDK, which is for Java
applications that are already running and need to consume Configuration Store,
Secrets Vault, and future CloudShell-managed services.

### ADR-20260702-002: Treat volume max sizes as storage-owned observations first

CloudShell volume max sizes represent an intended storage boundary and the
basis for quota-style operational warnings. The storage or volume provider
owns whether a max size can be hard-enforced by the backing system. CloudShell must not claim
generic filesystem or Docker volume enforcement when the backing storage only
supports ordinary host-path or daemon-managed mounts.

The first platform behavior is observation: volume resources can carry a
configured byte max size, resource monitoring reports current usage, remaining
bytes, utilization, and whether the observed usage has reached the max size,
and usage recording stores those points over time. Reaching the max size is a
monitoring warning that can indicate unexpected growth or a misbehaving
workload. It does not by itself block writes or lifecycle operations.
Fixed-size snapshots may be shown as used and unused space within the max size;
recorded usage over time remains a time-series visualization.

Future provider-backed storage implementations may report stronger enforcement
only when they can prove the backing runtime enforces the limit, such as
through a quota-capable filesystem, storage driver, or managed storage service.

### ADR-20260702-001: Treat C# app hosts as launcher clients by default

C# app-host authoring should follow the same integration pattern as
TypeScript/JavaScript and future language SDKs. A C# launcher app defines the
distributed application with Resource Model builders, emits a
ResourceTemplate, and uses the CLI or Control Plane API to start or target a
CloudShell host profile. The launcher package must not reference
`CloudShell.ControlPlane`, `CloudShell.Hosting`, or provider runtime services.
Application launcher projects can reference provider builder packages for the
resource types they declare.

A CloudShell host profile remains the .NET process that composes the Control
Plane, Web UI, provider packages, runtime adapters, authentication, and
persistence. `CloudShell.LocalDevelopmentHost` is the stable built-in local
development host profile for launchers that do not need to customize
CloudShell. Existing combined-host APIs remain supported for compatibility,
host-profile customization, and specialized cases, but new local-development
samples should prefer a launcher/profile split unless they are specifically
proving combined-host behavior.

This keeps C# from becoming a privileged resource-authoring path and gives
all language integrations the same durable boundary: ResourceDefinition-based
templates plus the Control Plane API.

Related proposal: [Cross-language local development](docs/proposals/core/cross-language-local-development.md).

## 2026-07-01

### ADR-20260701-003: Start cross-language bootstrapping with a CloudShell CLI

CloudShell should introduce a first-party CLI before building language-specific
launcher SDKs. The CLI is the stable local automation entry point, similar in
role to Azure CLI: it manages CloudShell host processes, discovers or records
the active Control Plane endpoint, performs common resource operations, applies
resource templates, configures selected local machine development affordances,
and later owns login/profile selection for command-line workflows.

The CLI communicates with CloudShell hosts through the Control Plane API. It
does not validate provider-specific resource semantics, dispatch lifecycle
operations directly to providers, or become a second resource manager. Starting
a host is process management; applying a template, querying status, and future
resource operations are Control Plane API calls using normal identity.
Although the first local workflow can manage a daemon process, the same CLI
must be able to target any Control Plane host by URL and, later, by a named
profile.

Local machine configuration commands, such as adding development host-name
mappings to a hosts file, are CLI-owned system integration commands. They must
be explicit, visible, and permission-aware. The CLI may tell the user to rerun
with elevated privileges or target a custom hosts file, but it should not
silently escalate with `sudo` or persist secrets in local daemon state.

For the first implementation, bearer tokens can be supplied explicitly or
through environment variables so authenticated Control Plane APIs are usable
without designing the full profile store. Tokens must not be written to daemon
state. A later credential/profile store should be standardized in one
well-known CloudShell location, similar in role to Azure CLI's local profile,
so CLI commands and language SDK launchers can resolve the active account,
Control Plane target, environment, and credential material consistently.

Related proposal: [Cross-language local development](docs/proposals/core/cross-language-local-development.md).

### ADR-20260701-002: Keep local-development host authoring ecosystem-neutral

CloudShell should not require C# as the only launcher authoring language for
local distributed development. The core host, Control Plane, and default UI can
remain .NET-based, but TypeScript, JavaScript, Java, Python, and other
ecosystems should be able to define the resource graph, launch or attach to a
CloudShell host, and operate the environment through the same Control Plane API.

The stable boundary is the Resource model, not a language-specific launcher
schema. External language SDKs should emit ResourceDefinition-based templates
or use equivalent Control Plane API requests, then rely on the .NET Control
Plane for validation, provider setup, lifecycle actions, persistence,
diagnostics, telemetry, and Resource Manager projection. A launcher or CLI may
own process startup, readiness, settings, and shutdown forwarding, but it does
not become a parallel resource manager.

Source language can be recorded as non-secret source metadata for diagnostics
and UI explanation, but it must not change resource identity, lifecycle
semantics, provider behavior, authorization, or persistence. Persisting an
externally authored graph follows the same rule as C# programmatic resources:
it records accepted resource state into the Control Plane and is separate from
deployment to another environment.

Related proposal: [Cross-language local development](docs/proposals/core/cross-language-local-development.md).

### ADR-20260701-001: Keep Control Plane application defaults separate from UI shell registration

CloudShell's Aspire-like application setup should produce an opinionated
Control Plane application by default, not a combined UI and Control Plane
host. The Control Plane owns the runtime/resource-management surface and can
register built-in Resource Model provider defaults through an application
preset such as `AddCloudShellControlPlaneApplication(...)`.

The CloudShell UI remains an explicit shell surface. Hosts that want the UI in
the same ASP.NET Core process should call `AddCloudShellUi(...)` separately.
UI extensions, Resource Manager UI extensions, and provider-owned Resource
Manager views belong in the UI registration callback so UI composition stays
separate from Control Plane provider/runtime registration.

`AddCloudShell()` remains a convenience for the combined development host, but
the architectural split is Control Plane first, UI opt-in.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-30

### ADR-20260630-001: Keep host-level authoring context outside resource templates

CloudShell should keep `ResourceGraphBuilder` focused on resources
and templates. Host-level capabilities that can influence resource construction,
such as identity-provider registration and default identity-provider lookup,
belong to the Control Plane authoring context used by host registration
methods such as `DefineResources(...)` and `DefineInitialTemplate(...)`.

That context may extend or wrap the graph builder so provider-owned resource
builder methods remain available, but metadata such as identity providers is
not emitted as `ResourceDefinition` entries and is not part of
`ResourceTemplate` interchange. The Control Plane context copies that metadata
to Control Plane services, such as the identity-provider catalog, when the host
registers the resources.

Resource defaults that are themselves resources, such as the Host network or
default container host, can remain lazy `ResourceGraphBuilder` accessors because they
represent realized resources in the environment. Identity-provider defaults
stay outside resource templates until CloudShell deliberately introduces a resource type
for identity providers.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-29

### ADR-20260629-001: Name the Resource model and Runtime model

CloudShell should use **Host Environment** for the managed environment where
the complete realized model exists. The term describes the environment that
CloudShell manages, not the ASP.NET Core web host process.

CloudShell should use **Resource model** for the resource-focused subset of
the realized model. It contains resources, dependencies, endpoints, and
endpoint mappings or names. This is the model most users need when asking what
resources run in an environment and how they connect. Its graph representation
is the **Resource graph**.

CloudShell should use **Runtime model** for the fuller management and
orchestration model of the same host environment. The Runtime model includes
the Resource model as a subset and adds environment artifacts: orchestration
services, replica groups, replicas, routing bindings, retained or superseded
runtime revisions, and environment revisions. Its graph representation is the
**Environment Map** or runtime graph.

Resources, services, replica groups, replicas, and routing bindings are
environment artifacts in the Runtime model. They are not only deployment
internals. A deployment definition may define, update, replace, or retire
those artifacts, and an environment revision records the versioned outcome of
that realization.

Earlier draft terms such as **Host Environment Model**, **Environment Resource
Model**, and **Environment Runtime Model** are deprecated aliases for the
realized model, Resource model, and Runtime model respectively.

The canonical vocabulary lives in
[CloudShell Terminology](docs/terminology.md). Domain, resource, architecture,
proposal, and roadmap docs should link to that document instead of redefining
shared terms locally.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260629-002: Keep provider runtime integration behind adapter contracts

Resource model providers are extension packages. They own resource
semantics: type IDs, accepted attributes, validation, graph projection,
resource actions, and provider-owned operation descriptions. They should not
depend directly on host/runtime implementations such as local process
launching, Docker command execution, filesystem materialization, network
reconciliation, sidecar process hosting, or orchestrator controllers.

Runtime integration flows through adapter contracts shared by the provider
package and the host or default runtime integration package. A provider invokes
an interface that represents the provider-owned operation it needs, while the
host/runtime package registers the concrete implementation. This preserves the
extension dependency direction: providers register themselves and declare what
runtime capabilities they can use; the hosting environment decides which
concrete adapters are available.

Default reference implementations may live beside reference providers while
the Resource Model POC is being migrated. When those implementations become
host-shaped or reusable across providers, they should move behind a default
runtime integration package rather than becoming direct dependencies from
providers to the host. Missing adapters should surface clear diagnostics or
unavailable actions instead of causing providers to silently reach across the
runtime boundary.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-24

### ADR-20260624-001: Prove resource definitions in an isolated experimental project

CloudShell should prove the formal resource-definition model in a separate
`CloudShell.ResourceModel` project before moving the contracts into the
public `CloudShell.Abstractions` surface or integrating them into the Control
Plane pipeline.

The project is an experimental implementation boundary for
`ResourceDefinition`, `ResourceClassDefinition`, `ResourceTypeDefinition`,
resolved attributes, resolved capabilities, resolved operations, diagnostics,
attribute validators, and attached capability/operation provider contracts.
This lets the proposal's API shape be exercised by focused tests while the
model is still allowed to change.

The POC does not change current resource declarations, provider-specific
definition stores, Resource Manager persistence, Control Plane API contracts,
remote clients, or provider lifecycle behavior. Those integrations remain
future slices once the model proves useful and stable enough to graduate.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-21

### ADR-20260621-001: Design Control Plane scale-out around a primary controller and workers

CloudShell should eventually support Control Plane scale-out for shared
on-premise environments. API-facing Control Plane hosts should be able to run
as replicas behind a load balancer, while singleton duties such as lifecycle
reconciliation, resource-state convergence, lease-sensitive provider actions,
and scheduled polling run through a primary controller role.

The primary controller role should not be tied to a specific process forever.
It should be coordinated through a durable lease, leader election, or
equivalent store-backed ownership mechanism so a different Control Plane
process can take over after failure. Control Plane APIs must remain the
authorization and validation boundary regardless of which process currently
owns controller duties.

Subsystems that do not need to live in the request-serving API process should
be candidates for independent worker processes. Examples include log-source
readers, log persistence, telemetry ingestion, health polling, notification
fan-out, and provider reconciliation. These workers should consume explicit
work, leases, subscriptions, or source assignments rather than each API
replica independently polling or streaming the same external source.

Resource Manager should continue to present one coherent Control Plane even
when the backing deployment is split into API replicas, a primary controller,
and background workers. The implementation must preserve resource-level
authorization, resource/event correlation, auditability, and provider
ownership boundaries.

This is future scale-out direction. The local-development MVP can keep the
combined in-process host, but new Control Plane subsystems should avoid
assuming that all stateful background work runs inside every API host.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-19

### ADR-20260619-006: Gate observability by signal permissions and resource read access

Observability is a separate product area from resource inspection and resource
operation. CloudShell uses a grouped `observability.read` permission for the
Telemetry workspace plus signal-specific permissions for logs, traces, and
metrics: `observability.logs.read`, `observability.traces.read`, and
`observability.metrics.read`.

The grouped permission allows all observability signal views. Signal-specific
permissions allow hosts and administrators to grant logs, traces, or metrics
independently while still keeping the views grouped under Observability in the
shell.

Observability permissions do not override resource access. Control Plane
telemetry queries must filter log descriptors, trace spans, and metric points
to resources where the caller has read-level resource access. Resources the
caller cannot read are not listed in observability data. Reference-level
resource access can later support locked topology nodes, but detailed logs,
spans, metrics, attributes, endpoints, and trace rows require resource read
access.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260619-005: Model resource access as ordered effective levels

CloudShell authorization distinguishes whether a caller can discover a
resource as a graph reference, inspect it, operate it, or manage it. This is
modeled as an ordered `ResourceAccessLevel`: `None`, `Reference`, `Read`,
`Operate`, and `Manage`.

`Reference` is a first-class access level, not a UI workaround. It allows a
resource to appear as a locked or redacted node when it is needed to explain an
authorized resource, dependency, topology edge, trace, health rollup, or other
relationship, without exposing resource details, telemetry attributes,
endpoints, configuration, logs, health details, or actions. `Read` allows
inspection. `Operate` allows resource operations and therefore includes
inspection. `Manage` allows administrative management and remains the
compatibility superset for resource actions.

Provider-declared `ResourceVisibility` remains separate. Visibility describes
the resource's default graph/display behavior, such as normal, hidden, or
diagnostic. `ResourceAccessLevel` describes the current caller's effective
authorization. The Control Plane should compute and enforce effective access at
manager/API boundaries; UI components should render the resulting state and may
show locked references where the caller has only `Reference`.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260619-004: Store resource health as Control Plane snapshots

Resources declare health checks as resource-model intent, but the Control
Plane owns executing those checks and storing observed health snapshots. UI
hosts and other clients must read the latest Control Plane health state instead
of probing resource endpoints directly. This keeps browser sessions and split
UI hosts from multiplying probe load against managed services.

Liveness is an observation; health is an assessment. A liveness probe answers
whether a resource or runtime scope appears alive enough for lifecycle and
recovery policy. A health result may assess liveness together with readiness,
dependency state, provider-owned status, and aggregate endpoint data exposed
by the application or provider.

The latest health state is an operational cache and should always be available
when resources declare checks. Historical health snapshot retention is separate
and should be opt-in for local development, because short-lived local sessions
often need current state without accumulating history. Health state is retained
through a store abstraction so the local development host can start with a
latest-state cache and optional bounded in-memory history while database-backed
persistence can retain health history across restarts. Hosts opt into retained
history through appsettings under `ResourceManager:Health`, including the
snapshot store and retained snapshot count. Database-backed snapshots use the
Resource Manager persistence database configured under `Persistence`.

This follows the same direction as logs, traces, metrics, and resource events:
operational data is collected or ingested into the Control Plane, then queried
by UI and API clients.

Historical health snapshots are useful beyond the Health workspace. They should
be queryable for future correlation with traces, logs, metrics, lifecycle
events, and larger environment snapshots that summarize state across several
operational areas.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260619-003: Split built-in application resources by provider boundary

The built-in application capability is a package of resource providers, not a
single provider that owns every application-shaped resource. Executable
applications, ASP.NET Core projects, container apps, and SQL Server each have
their own provider identity for registration, lifecycle dispatch, templates,
programmatic declarations, orchestration descriptors, and future resource model
evolution.

These providers may share internal application infrastructure for common
runtime concerns such as local process execution, container-backed startup,
environment variables, endpoint projection, logs, monitoring, templates, and
orchestration. Shared infrastructure should not reintroduce an active aggregate
provider boundary. The legacy `applications` provider id is compatibility
metadata for old templates and declarations, not a registered built-in provider.

Provider capability interfaces should also follow the resource boundary.
Shared infrastructure may implement reusable operations internally, but only
the provider whose resource type owns a capability should advertise that facet
through interfaces such as image update, replica update, or orchestrator
service procedures.

The shared application service is infrastructure, not a provider. It may expose
methods used by built-in providers, but it should not implement provider-facing
facet interfaces directly.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260619-002: Make CloudShell UI a generic extensible shell

CloudShell UI should evolve into an independently useful shell platform, not a
Resource Manager-specific application. Resource Manager remains the most
important built-in shell extension and the primary MVP proof, but the shell
should own generic composition primitives that Resource Manager and other
extensions can share.

The composition engine is a reusable shell-structure substrate, not a
mechanism that can only run inside CloudShell UI. It stores low-level
structure and relationships between content. CoreShell uses it below its
framework-neutral UI extension services as a CMS-like toolkit for building
shells, and presenter or sandbox hosts can use the same model for pages and
layouts when they need dynamic composition. Shell integrations should target
CoreShell services rather than the lower-level composition graph directly.
Domain shells such as CloudShell can build their own domain-focused extension
points on top of CoreShell.

The first implementation proof should split the composition surface into two
libraries: `CoreShell.Composition` for framework-neutral core facilities
such as typed IDs, graph registration, validation, and target resolution, and
`CoreShell.Composition.Blazor` for plain Blazor components and routing
context integration. The Blazor components should not depend on Fluent UI,
Bootstrap component packages, CloudShell Hosting, Resource Manager, or the
CloudShell extension model. Host applications can style the plain markup with
ordinary CSS or build their own renderers over the core library.

CloudShell extension integration should be layered on after the standalone
composition structure is credible. The extension adapter maps CloudShell
extension contributions into the core composition graph; it should not make
the core graph depend on CloudShell extension contracts.

Persisting parts of the composition graph can become a later CMS-like
capability, but persistence should target durable core graph metadata rather
than Blazor components. Component types, service wiring, capability checks,
and executable UI remain code-owned integration concerns.

CloudShell should eventually host the composition root from the core shell
main layout so navigation, topbar services, notifications, routed pages, and
nested outlets share the same resolved composition context. That lets
integrating services target shell-provided IDs without each page wiring the
composition engine independently.

The target shell model is a validated layout/content graph with CMS-like
dynamic composition, not a menu or tab API. Navigation hierarchy and content
hierarchy are separate. Menu nodes describe menus, menu item groups, menu
items, and sub-menu items. Content nodes describe addressable pages,
sub-pages, slots, section containers, and sections. A menu item can target
content by ID without owning the content hierarchy. It should generalize the
reusable layout ideas already present in shell-hosted views and Resource
Manager tabs: grouped local navigation, selected page state in the URL,
dynamic component hosting, ordered sections, context injection, and
renderer-owned presentation. Extensions contribute components, metadata,
labels, icons, capability declarations, layout IDs, and calls to public domain
managers. The host owns layout graph validation, ID-based link and deep-link
resolution from registered content route metadata, ordering, accessibility,
startup validation, permission-aware visibility, and conflict handling. Razor
and Blazor still own route matching through normal routing mechanisms such as
the `@page` directive.

This keeps Resource Manager UI extensions resource-specific while avoiding a
Resource Manager-only shell. Resource Manager should adapt its tab, predefined
view, and section contracts onto generic shell composition primitives rather
than making `ResourceTabContribution` the generic shell API. A provider can
contribute resource tabs and sections through Resource Manager contracts, and
can also contribute broader shell pages, settings, notifications, or dashboard
content through generic shell contracts.

For MVP, broad shell composition is deferred behind local-development
convergence. Resource Manager changes should still avoid page-specific
shortcuts that would block the future composition model.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260619-001: Keep built-in identity persistence separate from Resource Manager persistence

CloudShell uses two persistent stores when the built-in identity provider is
database-backed: the Resource Manager database and the built-in identity
database. The Resource Manager database owns platform and Control Plane state
such as resource registrations, groups, dependencies, declaration persistence,
grant intent, activity, events, and provider-owned platform records. The
built-in identity database owns provider state such as users, password hashes,
roles, claims, tokens, and ASP.NET Core Identity records.

This mirrors the boundary that external identity providers already impose.
Keycloak, Entra ID, Active Directory, and other providers own principals and
credentials outside the Resource Manager database. The built-in provider may
run in-process for local development and simple on-premise hosting, but it is
still an identity provider and should keep its persistence isolated.

Resource Manager stores identity provider registrations and desired
access-control grant intent. Identity providers apply or reconcile that intent
through provider hooks. Resource Manager must not silently reuse its database
for built-in identity persistence. Local development can default to two SQLite
files; on-premise hosting can use two SQL Server databases, preferably with
separate credentials.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-18

### ADR-20260618-002: Model access control as principal-to-resource grants

CloudShell access control follows the common IAM shape: a principal receives a
permission grant on a protected resource. Principals are actors, not resources.
A principal can be a user, group, service account, service principal, managed
identity, workload identity, resource identity, provider-owned identity
reference, or automation identity.

Resource identity bindings remain per-resource identity intent. They matter
when a resource itself should act as a principal, acquire credentials, or be
provisioned by an identity provider. They are not required for a resource to be
protected by grants. The protected resource is the target of the grant, and it
can be a configuration store, secrets vault, volume, network, application,
load balancer, or any other managed CloudShell resource.

The current Resource Manager Access control UI uses resources with identity
bindings as the first principal source because that is the principal set the
platform can resolve and provision today. This is transitional. Future user,
group, service-account, and provider-owned principal sources should feed the
same grant model and UI vocabulary instead of adding separate resource-specific
access paths.

Identity providers should integrate through provider-neutral hooks for setup,
directory queries, resource identity provisioning, access-grant reconciliation,
provisioning status, and runtime credential projection. A provider adapter can
call the backing authority directly, or it can call a provider-owned bridge
service that translates CloudShell principal and grant intent into systems such
as Microsoft Entra ID, Active Directory, OIDC/OAuth providers, RBAC
assignments, app roles, or groups.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260618-001: Use provider-neutral scopes for multi-instance telemetry

Telemetry belongs to the stable resource users manage by default, even when a
provider implements that resource with multiple runtime instances, shards,
replicas, partitions, workers, or other lower-level artifacts. Logs, traces,
and telemetry metrics should open at resource scope so users can investigate
the managed service without navigating to hidden or provider-owned
implementation resources.

When a resource has one observed telemetry scope, the resource Telemetry views
should not show a scope selector. When multiple scopes exist, Logs, Traces, and
Metrics should expose a compact selector whose default is `All instances`.
Individual options represent provider-defined telemetry scopes, not independent
management targets. A container app replica is one scope kind, but the same
abstraction should work for other providers that expose multiple resources or
runtime units as telemetry scopes.

Telemetry records should carry the stable resource identity plus optional
provider-neutral scope dimensions, such as scope resource ID, scope name, and
scope kind. Providers can add more specific dimensions such as replica ordinal,
container name, partition ID, or deployment revision. Logs use the scope to
filter or combine source output. Traces remain trace-first and service-aware:
scope filtering may narrow displayed spans, but it should not redefine the
trace as belonging only to one implementation unit. Telemetry Metrics should
default to resource-level aggregate views and allow per-scope filtering or
breakdowns. Provider-observed CPU, memory, restart count, uptime, and runtime
status remain Resource Metrics under Management > Monitoring, not Telemetry
Metrics.

Resource observability should also announce telemetry sources. A source
describes the producer or collection mechanism, such as provider-owned,
OpenTelemetry exporter, or Prometheus/OpenMetrics-style endpoint telemetry.
The shell and remote consumers can use the source metadata to understand that a
resource serves telemetry without having to know whether the data arrived
through OTLP, was scraped from a standards-based endpoint, or was supplied by a
provider. Source metadata can carry scope
descriptors so multi-replica, multi-partition, or multi-worker resources expose
their selectable telemetry units consistently across resource Telemetry tabs
and common Observability views.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-17

### ADR-20260617-001: Make container app replicas an explicit scaling mode

Container apps default to single-instance execution. A single-instance
container app can bind its own endpoint directly and does not need a load
balancer just because it is a container app.

Replicas are an explicit scaling mode, not merely the default value of a
replica-count field. Programmatic declarations opt into scaling with
`WithReplicas(...)` or a replica count greater than one. Resource Manager owns
scaling through a dedicated Application > Scale and replicas tab, where users
enable replicas, set the desired count, and inspect projected runtime replica
artifacts.

When a container app has inbound endpoints and replicas are enabled,
CloudShell must provide an ingress or load-balancer strategy so traffic can be
distributed across instances. The endpoint is still owned by the container
app: a single container binds it in single-instance mode, and an ingress or
load balancer binds it on behalf of the app in replicated mode. Worker-style
replicated apps without inbound endpoints do not require a load balancer. A
later guided Resource Manager flow should prompt users to assign or create a
load balancer/ingress provider when replicas are enabled for an
endpoint-bearing app.

Revision management remains a separate future Application view. The current
Deployment tab can show and update the current projected revision, but
rollout history, rollback, activation, and traffic splitting should not be
mixed into Scale and replicas.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-15

### ADR-20260615-004: Separate resource identity, name, and display name

CloudShell follows cloud-platform naming terminology. `Resource.Id` is the
immutable platform identity or derived resource path used by dependencies,
permissions, resource events, activity logs, provider state, API calls, and
automation. `Resource.Name` is the scoped unique resource name users and
programmatic declarations normally provide, such as `api` or `orders--api`.
`Resource.DisplayName` is an optional presentation label, such as
`Orders API`, for Resource Manager and other user-facing surfaces.

Activity logs should display or retain the resource ID as the canonical
resource address even when display names are enabled. Programmatic
registration APIs should take resource names and domain-specific parameters;
providers derive resource IDs from those names unless the caller passes an
already-qualified resource ID for advanced or compatibility scenarios.
Optional labels are applied with `WithDisplayName(...)`. Resource Manager
create flows should ask for Name first, then an optional display name when
display names are enabled.

The projected `Resource` model carries explicit `Name` and `DisplayName`
values, and Resource Manager should use `DisplayName` only as a presentation
label when display names are enabled. Resource Manager should keep the resource
ID visible in detail and overview surfaces, provide a display-name preference,
and later add display-name editing without changing the stable resource ID,
name, type, provider identity, dependencies, permissions, or other stable
references.

CloudShell does not require one global naming scheme, but teams may use
structured resource names, configuration keys, and secret names when that helps
map resource hierarchy into JSON configuration, environment variables, or
DNS-safe projections. The optional `--` separator is acceptable guidance for
hierarchy that needs to travel through systems where `:` has configuration
path meaning or is not accepted.

Character and length restrictions are provider-owned rather than global
CloudShell rules. Different backing platforms, such as Azure, AWS, local
files, DNS providers, container hosts, and future deployment providers, impose
different constraints. The built-in Configuration Store should remain broad
and App Configuration-like, while rejecting names that cannot sensibly
round-trip through text configuration. The built-in Secrets Vault should use a
Key Vault-style secret-name shape and rely on `--` for hierarchical .NET
configuration loading.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260615-003: Keep managed SQL Server distinct from container apps

SQL Server is a managed database service resource, not a generic container
application. The current `application.sql-server` implementation may continue
to use the container-backed application runtime as a transitional local
development bridge, but future SQL Server Resource Manager UX should present
database-oriented configuration and operations instead of generic container app
deployment controls such as image rollout, revisions, replicas, or app
ingress. If a provider uses a container internally, that runtime artifact is an
implementation detail or contextual diagnostic child, not the SQL Server
resource's primary management model.

`application.sql-server` should project as a managed service, not as a
container app, unless the user explicitly declares a generic container app.
Future SQL Server authoring should expose validated SQL Server concepts such as
version and edition instead of arbitrary image override APIs such as
`WithImage(...)`.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260615-002: Introduce deployment and runtime-owned resource metadata before public rollout features

Container apps need deployment, revision, and runtime-owned resource relationships to become a useful managed-service primitive. Add the shared abstractions and resource metadata first, use them internally for container apps and provider/orchestrator runtime artifacts, and keep them out of the normal public product surface until the model is proven. A container app remains the user-facing resource; orchestrator deployments/revisions and runtime-managed containers, replicas, endpoint registrations, or provider-owned artifacts are lower-level implementation and diagnostic entities that may be hidden from normal Resource Manager lists.

Hidden from global inventory does not necessarily mean internal. A child
resource such as a replica under a container app or a volume under a Storage
resource can be hidden from the top-level inventory by default while still
being part of the visible resource graph when the user has permission.
Resource Manager decides where those resources are presented, such as parent
pages, relationship views, or selectors. Internal managed artifacts are
stricter: they are provider, orchestrator, or runtime implementation details
and should never appear in the default user-facing graph.

Resources can still be handled individually by the orchestrator. When a
resource state or configuration change has runtime workload intent, the
orchestrator may derive a default deployment for that change so CloudShell can
track what was applied without requiring users to explicitly create or manage a
deployment resource.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260615-001: Separate product goal, roadmap, changelog, and ADR responsibilities

Keep the project goal, roadmap, changelog, and architecture decision log as separate documents with different responsibilities. `docs/goal.md` owns the durable product goal, `docs/roadmap.md` owns milestone scope and current task order, `CHANGELOG.md` owns dated landed changes, and `ADR.md` owns durable product and architecture decisions. Link between these documents instead of duplicating the same planning state in each one.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-14

### ADR-20260614-001: Separate host topology from installed environment capabilities

CloudShell distinguishes host topology from installed environment capabilities. A CloudShell host application is the ASP.NET Core app that hosts the CloudShell UI, the Control Plane, or both. A CloudShell environment is the managed local, team-owned, or on-premise cloud-like environment backed by Control Plane resource state, installed capability packages, and one or more UI hosts. Use capability package for NuGet-distributed installable environment capabilities, and reserve workload for runtime application execution concerns.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260614-002: Make container apps the primary MVP application exposure artifact

The MVP application environment path centers on container applications, app-owned exposure and discovery, virtual networks, public endpoints, load-balancer routes, and logical DNS/name mappings. Normal container app exposure should not require a `cloudshell.service` resource. Keep `cloudshell.service` optional for logical facades, imported services, non-application targets, and advanced routing until the deployment/orchestrator model is clearer.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260614-003: Treat storage and identity as MVP differentiators

Storage and identity are MVP differentiators from Aspire-style local orchestration. CloudShell should model volume resources and volume mappings so stateful services can be managed through Resource Manager, and it should validate the identity model against at least one third-party OIDC/OAuth provider in addition to the built-in development provider.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260614-004: Separate workload crash recovery from host restart recovery

Workload crash recovery is distinct from host restart recovery. Providers should project observed state when a workload crashes, while restart/no-restart/backoff policy belongs to an orchestrator layer or explicit future resource policy. Host restart recovery should reconcile resources that are bound to the host lifetime without treating every workload exit as a restart policy event.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260614-005: Make initial on-premise hosting the first post-MVP target

The first post-MVP target is an initial on-premise hosting scenario. It should prove acceptable Resource Manager operations, provider-backed cross-platform networking, virtual networks, ingress/public endpoint mapping, DNS/name mapping, network-level service discovery, event/integration points, and more complex validation samples.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260614-006: Grow host setup into an environment setup experience

Host setup should grow into a broader environment setup experience for platform operators. The setup flow should cover missing OS/runtime prerequisites and environment-level choices such as the default identity provider, default container host, default networking/DNS/service-discovery providers, and related readiness checks. Per-resource prompts remain useful when one resource requires a disabled or unconfigured capability.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-13

### ADR-20260613-001: Treat public exposure and API stability separately

Public exposure and API stability are separate decisions. Public APIs that are not yet stable must be labeled as preview, experimental, or unstable, with clear ownership, expected change surface, and path to stability.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260613-002: Keep logs text-compatible while adding structured metadata

Provider-owned operational logs remain text-compatible with `severity` terminology and optional structured metadata on `LogEntry`: `category`, `eventId`, `traceId`, `spanId`, `exceptionSummary`, and string-only `attributes`. Resource events, audit records, diagnostics, metrics, traces, and future non-text payloads remain separate concerns.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260613-003: Built-in services dogfood public integration surfaces

CloudShell is an open platform. Built-in services and samples should dogfood the same public integration points, identity model, service APIs, lifecycle contracts, diagnostics, and authorization surfaces that extension authors and third-party service authors use unless a documented transitional exception is needed.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260613-004: Keep ASP.NET Core project endpoints explicit

ASP.NET Core project endpoints have an explicit source order: programmatic endpoint declarations win, `launchSettings.json` is used only when `WithLaunchSettingsEndpoints()` is declared, and the provider otherwise assigns a stable local development endpoint. Resource Manager UI create/update flows remain manual and do not read launch settings.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-10

### ADR-20260610-001: Use a host-first descriptor-driven container host abstraction

The container host abstraction is host-first and descriptor-driven. Providers resolve explicit or default container hosts through a shared resolver, keep provider-owned runtime state behind provider contracts, use host-oriented public naming, and report missing host placement through action capability reasons before orchestration dispatch.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-09

### ADR-20260609-001: Model load balancing as a provider-backed resource

Load balancing should be modeled as a resource abstraction over providers. Traefik is the proposed first provider target, with routes mapped to stable resource endpoints and raw ports treated as authoring convenience.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260609-002: Provider-owned runtime infrastructure selects a host resource

Provider-owned runtime infrastructure should select a host resource, where host means an instance of a runtime or control boundary CloudShell can target. Docker, Podman, containerd, schedulers, process managers, and appliance APIs are host runtime capabilities or provider-owned facts, not separate placement primitives.

Related changes: [Changelog](CHANGELOG.md).

## 2026-06-08

### ADR-20260608-001: Consumers use domain managers instead of generated HTTP clients

Consumers should use domain managers, not generated HTTP clients directly.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260608-002: Keep Control Plane stores and providers internal

Internal Control Plane stores and providers remain implementation contracts for the service process, not public client integration contracts.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20260608-003: Build servers deploy container apps by immutable image tag

Build-server container app deployments should push an immutable image tag to a registry, then call the authenticated Container Apps revision API with that tag. The Control Plane authorizes the caller, updates the image, creates the revision, and records resource events for traceability.

Related changes: [Changelog](CHANGELOG.md).

### ADR-20261126-010: Explicit provider UI surfaces share existing contributions

Configuration views and operational inspection panes use explicit builder methods
while retaining ResourceTabContribution, stable view IDs and existing routing.
Dashboard widgets use the existing CoreShell outlet instead of a parallel provider
widget registry. Inventory widgets describe registered lifecycle state; live
performance data requires an operational provider contract.

### ADR-20261126-011: Provider operations panes own their presentation

Explicit operations-pane contributions own their heading and panel layout by
default. They may request shell framing with `ownsLayout: false`. Configuration
views retain the grouped tab layout and shell framing. This separates pane
composition from resource configuration without hardcoding provider component
types into the shell renderer.


### ADR-20261203-001: Readable container names with ownership-aware adoption

Container names are runtime discovery aids, not CloudShell resource identities.
Implicit local container apps put environment and resource name before a stable
identity suffix and replica/ingress role. Preserve explicit names and adopt existing
owned names before mutations; fail closed when discovery cannot establish a single
owned name family. Never recreate workloads merely to update names or labels.
Native Compose projects, pods, and networks are not synthesized to mirror tenants,
environments, or resource groups. Use descriptive labels across hosts and native
grouping only where the provider's actual lifecycle supports it. See
[container names and adoption](docs/resources/container-apps.md#container-names-and-adoption).


### ADR-20261203-002: Share the default backing-container convention across providers

`ResourceContainerNames` supplies a built-in runtime naming convention to providers.
It is not a configurable naming-strategy framework. Providers supply owner identity,
resource name, environment/instance scope, role, and any host length constraint.
Names remain runtime details; use ownership-aware discovery when migrating defaults.
Configuration Store, Secrets Vault, and Device Registry use typed host discovery
before creation/removal so a failed host lookup cannot create duplicate workloads.
See [backing-container naming](docs/naming-conventions.md#backing-containers).

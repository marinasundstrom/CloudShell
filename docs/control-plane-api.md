# Control plane API

CloudShell should treat control-plane services as separate products from the WebUI shell. The shell remains customizable and extensible; shell integrations connect the shell to control-plane services through versioned API contracts.

## Naming

Use **CloudShell Control Plane** for the service and **CloudShell Control Plane API** for its HTTP contract.

Avoid naming the WebUI host as the control plane. The WebUI is the shell surface. The control plane owns resource inventory, registrations, lifecycle procedures, logs, and provider-backed operational data.

## Managed object transfers

A Control Plane with managed storage enabled hosts the
[Blob Storage API](resources/blob-storage.md#http-contract) at
`/api/storage/v1/containers/{container}/blobs`. Object bytes stay outside
the resource inventory. The destination requires a validated bearer token,
environment admission where configured and a data grant for the operation.

## Administration discovery

`IAdministrationManager.GetAdministrationAsync` projects the current
destination through `GET /api/control-plane/v1/administration`. Combined hosts
resolve the manager locally. Remote and routed shells use the admitted client.
The response is private and uncached. It contains the assigned installation,
tenant and environment IDs when available, shared settings read and configure
flags, operator and lifecycle review availability, directory access and tenant invitation capabilities.
No paths, scripts, credentials, grant lists or account details are returned.

An admitted caller with no available administration tools receives 404.
Clients treat a missing endpoint on older servers the same way. Scoped
operator discovery checks for compatible permission claims without enumerating
assignments. These flags guide navigation only. Managers recheck authorization
and the actual scope for each review or change. The destination cannot grant
access to shell extensions or local user management.

### Service directory and tenant membership

`GET /api/control-plane/v1/administration/members` and
`IAdministrationManager.GetMembershipDirectoryAsync` return
[the current membership directory](administration.md). The caller must
have `service.directory.read` or `tenant.members.read` in the admitted
environment. The response is private and uncached. Unavailable directories
return 404. Inspection records a `list-members` event. Local invitations
remain host operations and have no Control Plane HTTP route.

### Administration usage

`GET /api/control-plane/v1/administration/usage` maps to
`IAdministrationManager.GetAdministrationUsageAsync`. It requires
`administration.usage.read` plus directory or tenant member read permission.
The [usage summary](administration.md#usage) excludes resource IDs, individual
samples and attributes. It does not grant resource-level usage access.
The API returns 404 when unavailable and disables caching.

### Remote service administration

The destination requires a validated bearer, environment admission and a
`CloudShell-Context` header matching the caller and the entire assignment
from `whoami`. Cookies alone cannot access these operations.

- `GET /api/control-plane/v1/administration/service` requires
  `service.directory.read` and an assigned tenant. The response includes the
  directory, aggregate usage when authorized and invitation pause state when
  management is available. Responses are private and uncached.
- `PUT /api/control-plane/v1/administration/service/enrollment` takes a JSON
  boolean. True pauses invitations. False resumes them. A successful request
  returns 204. This requires both service directory and tenant management
  permissions. It never accepts a path, tenant override or resource action.

Use [service and tenant administration](administration.md) to understand
the scope of each permission. A tenant administrator's member permissions
alone cannot authorize the service endpoints.

## Installation discovery

[Installation discovery and destination identity](connections.md) use
  `GET /api/control-plane/v1/installation` and `GET /api/control-plane/v1/connection`.

`GET /api/control-plane/v1/whoami` returns a `CloudShellCaller` with
the admitted caller's connection identity and optional display name.
It is private and non-cacheable. Clients compare the identity with the
selected context. See [CLI device authorization](authentication-and-authorization.md#cli-device-authorization)
for the optional public login configuration and approval endpoints.

## Lifecycle administration

`ILifecycleEventManager` provides the same typed operations in process and
through `RemoteControlPlane`. The destination checks admission and
`control-plane.configure` on both calls. Disabled authentication bypass
cannot authorize retry. Responses use private, no-store caching.

- `GET /api/control-plane/v1/lifecycle-events` returns the configured tenant
  and environment IDs and their creation records. Each record includes
  its event ID, kind, creation time, optional completion time and retry
  availability. A missing completion means failed or interrupted delivery.
  Each event includes `attempts`. The report also includes
  `tenantStartupAttempts` and `environmentStartupAttempts` for that
  environment. Each list has up to 50 entries in descending attempt order.
  A `PreparationAttempt` carries a unique ID, number, trigger
  (`Registration`, `Retry` or `Startup`), UTC start, optional finish,
  [outcome](resource-storage.md#preparation-history) and optional numeric exit code.
  `Retry` denotes a manual request. New manual attempts include `retryAudit`
  with `actor` (destination access audit fingerprint) and `auditEventId`
  (GUID). Treat missing or null attribution as unknown on older retries.
  The destination derives both values. Repeated host registrations retain
  `Registration`. Missing history on older servers defaults to empty lists.
- `POST /api/control-plane/v1/lifecycle-events/retry` accepts a JSON string
  containing the event GUID. The destination rechecks the ID and completion
  under the journal lock. A successful response contains `true` for durable
  completion or `false` if delivery could not be confirmed. Refresh before
  retrying. No script, path, output or scope override crosses the API.

Unavailable, completed or out-of-scope targets return 404. Authentication
and admission may reject requests earlier. A failed journal read returns
503. The destination records review and retry attempts in the access audit.
See [recovery hosting](resource-storage.md#recovery-host) for unavailable
destinations.

## Effective access

`GET /api/control-plane/v1/resources/{resourceId}/effective-access` returns the
[effective access report](authentication-and-authorization.md#effective-resource-access)
for the authenticated caller. The destination resolves group membership, scope
and action permissions. A successful response contains `resourceId`, optional
`resourceGroupId`, `accessLevel`, `resourcePermissions` and `groupPermissions`.
Each decision includes `permission`, `allowed` and its matching `sources`.
The route sets `Cache-Control: private, no-store`. Missing and hidden resources
return 404. Environment admission still applies before the handler.

Remote consumers use `IResourceManager.GetEffectiveAccessAsync`. A 404 maps to
null, including on an older destination without the route. UI extensions,
launchers and SDKs must keep reports scoped to that caller and destination.
Never use a report to skip authorization or infer another user's grants.

### Inspect a directory principal

When the caller report has `canInspectPrincipals` set, use
`IResourceManager.InspectResourceAccessAsync(resourceId, identifier)` or
`POST /api/control-plane/v1/resources/{resourceId}/effective-access/inspect`.
Supply the exact directory key in the JSON body to keep it out of URLs.

```json
{ "identifier": "operator@example.test" }
```

[Scoped inspection](authentication-and-authorization.md#scoped-principal-inspection)
checks authority again on every call. The private, non-cacheable response is
a resource report with `isDirectorySnapshot` set. It omits the lookup string,
raw claims and unrelated grants. Invalid identifiers (empty, control characters
or more than 256 characters), missing authority, unavailable directories and
unknown or hidden principals produce the same 404 and null client result
after environment admission. A malformed request can fail at JSON binding.

### Change operator access

A caller report with `canManageOperators` offers
`IResourceManager.SetOperatorAccessAsync(resourceId, identifier, grant)`.
UI extensions, launchers and SDKs use the same destination binding and
[operator policy](authentication-and-authorization.md#operator-access).
Send `POST /api/control-plane/v1/resources/{resourceId}/effective-access/operator`
with a required boolean. Use false to remove the assignment.

```json
{ "identifier": "operator@example.test", "grant": true }
```

The private, non-cacheable response contains `granted` (assignment state)
and `changed` (false on an idempotent retry). Recheck effective access
for independent grants. The endpoint accepts no caller-supplied permissions
or roles. Missing or denied requests share inspection's 404/null behavior.
A missing grant flag fails binding and never implies revocation.

For a [group assignment](authentication-and-authorization.md#group-operator-access)
use `IResourceManager.SetGroupOperatorAccessAsync(groupId, identifier, grant)`
or `POST /api/control-plane/v1/resource-groups/{groupId}/effective-access/operator`.
The body, private response and rejection behavior are the same. A self
report offers `canManageGroupOperators` with a visible group ID when the
caller qualifies. This operation targets the named group, including future
members. Use the group route to remove the group assignment. Revoking on
one member cannot override an inherited grant.

### Review operator assignments

Call `IResourceManager.ReviewOperatorAssignmentsAsync()` or
`GET /api/control-plane/v1/operator-assignments/review`. The private,
non-cacheable report includes scoped `findings` and
`principalCheckIncomplete`. An empty list covers only eligible grants.
Follow [destination review rules](authentication-and-authorization.md#operator-assignment-review)
in clients, extensions, launchers and SDKs.

After individual confirmation, call
`RevokeOperatorAssignmentAsync(assignmentId, issue)` or
`POST /api/control-plane/v1/operator-assignments/{assignmentId}/revoke`
with the returned numeric `issue` as the JSON body (1 missing resource,
2 changed registration, 3 missing group, 4 missing principal, 5 unverified
legacy entry). Success returns the private operator change response.
Unknown, stale and denied changes return 404 or null. Refresh after changes.

## Versioning

The first HTTP API is versioned as `v1`:

```text
/api/control-plane/v1
```

The matching OpenAPI document is:

```text
/openapi/control-plane-v1.json
```

The repository also includes [ControlPlane.http](../ControlPlane.http) for
quick manual endpoint testing from editors that support `.http` files. Treat
that file as a practical scratchpad for useful Control Plane endpoints we want
to exercise during development, not as the exhaustive API contract. The
OpenAPI document remains the discoverable specification for the served HTTP
surface.

Configuration services expose a provider-owned runtime API under
`/api/configuration`. That API is separate from the Control Plane API because it
is consumed directly by resource processes and uses configuration-service access
tokens instead of user/session authentication. See
[Configuration services](configuration-services.md).

Resource-type API groups can exist when a domain operation needs a specialized
contract surface. For example, container app image deployment is exposed as a
Container Apps deployment operation, and container app replica count updates use
the same resource-type API group:

```text
POST /api/container-apps/v1/{containerAppId}/deployments
PUT /api/container-apps/v1/{containerAppId}/replicas
```

That endpoint still uses the Control Plane authentication boundary,
authorization checks, OpenAPI document, domain manager implementation, and
normal ProblemDetails error contract. Image update preflight failures use
`resourceImageUpdateUnavailable`, and replica update preflight failures use
`resourceReplicasUpdateUnavailable`, preserving the provider's readiness
message in `detail`. It is separate from `/api/control-plane/v1/resources` so
the core Resource Manager route group does not accumulate
resource-type-specific commands. See [Container apps](resources/container-apps.md).

Load balancers currently use the core Resource Manager API. Routes are projected
on the resource response, and provider application runs through the advertised
`applyLoadBalancerConfiguration` resource action. See
[Load balancers](resources/load-balancers.md).

Resource monitoring uses resource-scoped Control Plane API routes because it is
provider-observed management data for a selected resource, not application
telemetry ingestion:

```text
GET /api/control-plane/v1/resources/{resourceId}/monitoring/availability
GET /api/control-plane/v1/resources/{resourceId}/monitoring
```

The first route lets Resource Manager decide whether to show the generated
Management > Monitoring tab. The second route returns the current provider
snapshot when one is available. See
[Resource Monitoring and Usage](monitoring-and-usage.md).

Resource Manager deployment history is exposed as a Control Plane read model:

```text
GET /api/control-plane/v1/deployments
```

The route supports filtering by source resource id, deployment id,
orchestrator id, and maximum record count. It returns internal Resource
Manager deployment records and environment revision metadata for runtime work
derived from accepted resource state. It is not a user-authored deployment
template API. See
[Orchestration and Deployments](orchestration-and-deployments.md).

Resource template clients can read the installed code-first schema projection:

```text
GET /api/control-plane/v1/resource-definition-schemas
```

The response contains resource class definitions, resource type definitions,
and capability attribute schemas. Remote clients and the CLI use it to resolve
authored YAML or JSON paths to canonical attribute IDs before sending a typed
template to the apply endpoint. Provider implementations remain installed in
the Control Plane and are not transferred through this contract. See
[Resource templates](resource-templates.md).

`POST /api/control-plane/v1/resource-templates/preview` accepts the same
`ResourceTemplateApplyRequest` as apply. `IResourceTemplateManager.PreviewResourceTemplateAsync`
returns a [deployment preview](resource-templates.md#deployment-preview).
Pass its optional `reviewToken` on apply to reject stale submissions.

Set `observeRevisions` on apply for a best-effort `revisions` list.
`GET /api/control-plane/v1/resources/{resourceId}/deployment-revision`
maps to `IResourceDeploymentManager.GetDeploymentRevisionAsync`. Missing,
unreadable and unsupported resources return 404. See
[deployment revisions](resource-templates.md#deployment-revisions).


Application artifact upload is exposed as a resource-scoped Control Plane
capability for Resource Manager create/edit workflows. The implementation
still uses deployment-artifact contracts internally; the public route shape is
resource-first so the UI can treat the artifact as owned by the resource being
created or edited.

```text
GET  /api/control-plane/v1/resources/{resourceId}/artifacts/status
GET  /api/control-plane/v1/resources/{resourceId}/artifacts/layouts
POST /api/control-plane/v1/resources/{resourceId}/artifacts/upload
PUT  /api/control-plane/v1/resources/{resourceId}/artifacts/uploads/{uploadId}/content
POST /api/control-plane/v1/resources/{resourceId}/artifacts/uploads/{uploadId}/complete
GET  /api/control-plane/v1/resources/{resourceId}/artifacts/{artifactId}/revisions/{revisionId}
POST /api/control-plane/v1/resources/{resourceId}/artifacts/validate
```

The first implementation treats the artifact store configured for the Control
Plane instance as the direct upload target. Future transfer modes may pull
from other artifact sources into a supported runtime target, but the Control
Plane remains the authority for artifact revisions. Resource type providers announce the
supported artifact layouts for each resource type, and a resource definition
chooses either local-source mode or application-artifact mode, not both.
Artifact validation runs against a completed revision and returns the standard
resource-definition diagnostics shape.

Resource procedure responses return a primary `message`, optional restart
metadata, and a `signals` collection. Signals use the shared Resource Manager
severity vocabulary (`Success`, `Information`, `Warning`, `Error`) and carry
secondary procedure outcomes that should remain distinct from the main
completion message. For example, a start action can complete while dependency
auto-start runs in warn-and-continue mode and returns a warning signal for the
dependency that failed to start.

Notifications are Control Plane-owned user-facing records that a shell can
render as notifications, toasts, or both. The first API surface supports
querying per-recipient notification instances, creating producer-owned
notifications, and acknowledging or dismissing individual instances:

```text
GET  /api/control-plane/v1/notifications
POST /api/control-plane/v1/notifications
POST /api/control-plane/v1/notifications/{notificationId}/acknowledge
POST /api/control-plane/v1/notifications/{notificationId}/actions/{actionId}
POST /api/control-plane/v1/notifications/{notificationId}/dismiss
```

`GET /notifications` accepts `recipientKey`, `includeDismissed`, and
`maxNotifications`. Notification records carry title, message, severity,
status, recipient, source, optional resource/event/correlation identifiers,
an optional `templateKey`, lifecycle timestamps, optional action descriptors,
and string attributes. `acknowledge` is a notification state transition;
custom notification commands are modeled as action descriptors and invoked
through the action route. The Control Plane owns the notification record and
state transitions; the shell owns how records are presented.

Application telemetry remains resource-owned. `ResourceResponse.observability`
projects the stable signal declarations, provider-declared telemetry sources,
and selectable telemetry scopes for a resource. Consumers can list retained
traces and metrics by resource and optionally pass `scopeResourceId`,
`scopeName`, `scopeKind`, or `deploymentRevision` to narrow the result set.
Source metadata is advisory collection metadata: providers use it to describe
provider-owned streams, OpenTelemetry exporters such as OTLP, or
Prometheus/OpenMetrics-style endpoints. The retained telemetry APIs stay
query-oriented so shell views do not need to know which standards-based
transport or provider path produced the data.
For the full signal taxonomy and log/event/trace/metric/monitoring/health
boundaries, see [Observability](observability.md).

Combined log reads and live follow use operation-scoped log sessions:

```text
GET /api/control-plane/v1/log-sessions/entries?sourceId={sourceId}
GET /api/control-plane/v1/log-sessions/stream?sourceId={sourceId}
```

Clients repeat `sourceId` to select several catalogued sources. Entries carry
both the stable source ID and the normal `LogEntry` payload; the stream is
NDJSON. `ILogManager.OpenLogSessionAsync(...)` hides whether the consumer is
in-process or remote. The HTTP request owns the remote session lifetime, and
disconnecting disposes the Control Plane session and its provider-owned source
sessions. These routes are the integration surface for combined Resource
Manager views, CLIs, and extensions; consumers should not open one HTTP stream
per source and merge them outside the Control Plane.

The same routes are used for one source by supplying one `sourceId`. The former
`/log-sources/{logSourceId}/entries` and `/log-sources/{logSourceId}/stream`
routes have been removed so sessions are the sole read and live-stream API.
The Control Plane authorizes and coordinates each operation but does not ingest,
record, retain, or own the selected logs; source providers and their backing
systems own those concerns.

The current API surface remains snapshot/list based while CloudShell proves
basic monitoring support across resource providers. Future live telemetry and
resource monitoring updates for split-hosted UIs should use Control
Plane-owned streaming subscriptions rather than WebUI-to-provider
connections. That future streaming contract should be designed as a versioned
Control Plane API capability with the same authentication and authorization
boundary as the HTTP routes. SignalR over WebSockets is a likely ASP.NET Core
transport, while the domain shape should stay transport-neutral enough to
support polling fallbacks or other streaming transports later.

Keep breaking changes behind a new route and document, such as
`/api/control-plane/v2` and `/openapi/control-plane-v2.json`. Remote
control-plane adapters should pin the generated client to the major API version
they support.

## Environment identity

With [environment admission](authentication-and-authorization.md#tenant-membership-and-environment-admission)
enabled, `GET /api/control-plane/v1/environment` returns the destination's
`tenantId` and `environmentId` after authentication and membership checks.
It accepts no selector. An unauthenticated bearer request receives 401 and an
authenticated non-member receives 403. Hosts without admission omit the route.
`BoundControlPlaneEnvironment.GetIdentityAsync` uses the same destination and
credentials as management calls. Admission grants no resource permissions.

## Default container host settings

GET and PUT `/api/control-plane/v1/container-host-settings` expose
`IDefaultContainerHostSettingsManager`. GET returns saved and effective defaults
plus fields controlled by host configuration. PUT accepts
`DefaultContainerHostSettings` and returns a validation result and updated snapshot.
Reads require `control-plane.read` or `control-plane.configure`.
Only `control-plane.configure` permits writes. Snapshots expose `canConfigure`
for the signed-in destination caller. Values are shared
Control Plane settings, not per-user preferences. Explicit host resources retain
their own placement and connectivity. See
[Default host settings](resources/container-hosts.md#default-host-settings) for
precedence, persistence, runtime boundaries, and lifecycle requirements.

## Shell integrations

Shell integrations should depend on the `IControlPlane` facade, or
one of its narrower resource, template, log, trace, metric, or monitoring
manager facets, instead of
in-process control-plane stores, providers, or generated Web API clients. The
facade is intentionally domain-shaped: consumers ask to list resources, execute
resource actions, read logs, inspect resource monitoring, or import templates
without caring whether those operations are local service calls or HTTP
requests.

In combined hosts, CloudShell registers `InProcessControlPlane`, which
adapts the existing services. In split hosts, an integration registers a remote
implementation that maps the same interfaces to generated OpenAPI clients.

```csharp
builder.Services.AddRemoteControlPlane(
    new Uri("https://control-plane.example.com"));
```

A typical remote adapter owns:

- a generated `v1` control-plane client
- configuration for the target control-plane service base URL
- authentication/token forwarding for calls from the shell to the control plane
- mapping between Web API DTOs and the CloudShell domain abstraction

This keeps the WebUI deployable and versionable separately from the service
while preserving the extension model described in
[shell customization design goals](shell-customization.md).

Provider packages that run inside the Control Plane can keep using lower-level
interfaces such as `IResourceManagerStore`, `IResourceRegistrationStore`,
`ILogStore`, and provider contracts. Those interfaces are implementation
interfaces for the service process; `IControlPlane` is the shell and
integration boundary.

## Authentication

Implemented today, the Control Plane API uses the configured ASP.NET Core
authentication pipeline and CloudShell authorization checks. It is protected
whenever CloudShell authentication is enabled. Disable that boundary only for
isolated local development by setting `Authentication:Enabled` to `false`; in
that mode, the Control Plane API is intentionally unauthenticated and
authorization allows all operations, including resource inspection, resource
actions, and observability queries. Local permission-boundary tests can still
exercise claim evaluation while ASP.NET Core authentication is disabled by
setting `Authentication:EvaluateClaimsWhenDisabled` to `true` and supplying a
mock authenticated principal.

The Control Plane API should use the same authorization decisions regardless of
whether it is called in-process or over HTTP. The transport is the part that
changes:

- Combined hosts use the current ASP.NET Core authenticated user directly.
- Split hosts call the API over HTTP with authentication material for the
  Control Plane protected API resource, supplied by the remote adapter's
  configured Control Plane credential.

The remote adapter supports a provider-neutral credential abstraction for
Control Plane calls. Built-in modes cover no credentials, static bearer tokens,
client-credentials tokens issued by the Control Plane token authority, and
CloudShell resource credentials.

Authored services that run as CloudShell resources should use the same
Azure-like SDK pattern as built-in services: create a
`DefaultCloudShellResourceCredential` and pass it to the Control Plane client
instead of moving raw tokens, client IDs, or secrets through domain method
calls. See [SDK clients](sdk-clients.md) for package boundaries and the
shared credential contract.

```csharp
var credential = new DefaultCloudShellResourceCredential();
var controlPlane = new RemoteControlPlane(
    new Uri("https://control-plane.example.com"),
    credential,
    ["ControlPlane.Access"]);

var resources = await controlPlane.ListResourcesAsync();
```

DI registration supports the same object-based credential flow:

```csharp
builder.Services.AddRemoteControlPlane(
    new Uri("https://control-plane.example.com"),
    new DefaultCloudShellResourceCredential(),
    ["ControlPlane.Access"]);
```

This is the default platform SDK shape for the MVP. Service-specific SDK
clients, such as future configuration-store or secrets-vault clients, should
layer over the same `CloudShellResourceCredential` contract instead of defining
independent credential mechanisms.

For OAuth-based deployments, remote adapters should request a token for the
Control Plane API resource and required scope, then attach it to each request:

```http
Authorization: Bearer <control-plane-access-token>
```

The Control Plane service validates the credential, builds the
`ClaimsPrincipal`, and then applies the CloudShell permission and resource-scope
checks described in [Authentication and authorization](authentication-and-authorization.md).
For OAuth, validation includes the issuer and the Control Plane API
audience/resource.

In browser-based split deployments, prefer a server-side UI/BFF boundary. The
browser authenticates to the UI host with its normal cookie, and the UI host
configures a Control Plane credential for the remote `IControlPlane` adapter.
This keeps Control Plane credentials out of browser storage unless the
deployment explicitly chooses a public-client flow.

Model this after Azure SDK credentials: callers configure a credential object,
the client requests authentication material for the Control Plane protected API
resource, and the HTTP pipeline attaches the required headers or metadata.
Application and extension code should not pass raw tokens, API keys, or
provider-specific credentials through `IControlPlane` method calls.

In Azure-style OAuth configuration, each separately hosted service is an API
resource. The Control Plane API should have its own resource identifier, such
as `api://cloudshell-control-plane`, with delegated scopes or app-only
permissions defined on that resource. Other authentication providers can expose
the Control Plane as a service identity, gateway route, mTLS identity, signed
request target, or another protected API abstraction.

This does not mean every CloudShell inventory resource is automatically an
independently protected API resource. Register separate provider-specific
authentication metadata only for hosted services that accept direct protected
calls. Resources accessed only through the Control Plane use the Control Plane
authentication boundary and CloudShell's resource authorization checks.

For direct calls to a resource service API, the resource service is the policy
enforcement point. A service running in its own process or container must
validate the credential itself, even when CloudShell registered the resource,
started the container, or provided endpoint and credential metadata.

The protected resource metadata described here is also directional. Today,
CloudShell protects the Control Plane API boundary and leaves direct service API
protection to the service implementation.

## OpenAPI Client Generation

Use generated C# clients inside remote `IControlPlane`
implementations. The control-plane service should own the OpenAPI document; the
remote adapter consumes a pinned document and generates typed clients during
build or as part of package generation. UI and extension code should depend on
the domain managers, not the generated client.

The OpenAPI document must describe the domain-shaped resource projection. The
`GET /api/control-plane/v1/resources` response schema references
`ResourceResponse`, and `ResourceResponse` includes `resourceClass`,
`attributes`, `identity`, `resourceActions`, `source`, `managementMode`,
`visibility`, `ownerResourceId`, and `cleanupBehavior`. `identity` is an
optional resource identity binding with kind, provider ID when resolved,
subject, scopes, and non-secret claim metadata. `resourceActions` is a
dictionary keyed by action ID whose values include required permission, method,
and href affordances. Runtime-managed resource metadata is described in
[Provider-created and runtime-managed resources](runtime-managed-resources.md).
Creation requests include `startAfterCreate` as an explicit lifecycle option.

Resource permission grants are exposed through the same domain-shaped Control
Plane API:

```text
GET /api/control-plane/v1/resource-principals
GET /api/control-plane/v1/resource-permission-grants
GET /api/control-plane/v1/resource-permission-grants/status
POST /api/control-plane/v1/resource-permission-grants
POST /api/control-plane/v1/resource-permission-grants/revoke
POST /api/control-plane/v1/resource-permission-grants/evaluate
POST /api/control-plane/v1/identity-providers/{providerId}/setup
POST /api/control-plane/v1/resources/{resourceId}/identity/provision
GET /api/control-plane/v1/resources/{resourceId}/identity/provisioning-status
```

These endpoints list principals, list declared grants, list provider-reported
grant effectiveness status, assign or revoke grant intent, and evaluate
whether the declared model contains a matching grant.
Principal lookup combines resource identities from the CloudShell resource
model with provider-backed directory data from identity provider integrations.
The built-in provider can also expose in-memory test users for local
development.
Assigning or revoking a grant updates CloudShell's desired access model;
applying that change to provider-owned identity systems is part of identity
provider provisioning or reconciliation. Resource action execution can also
include `actingIdentityResourceId` and optional `actingIdentityName` query
values; when present, the Control Plane evaluates declared grants for that
resource identity instead of using the current user's resource permissions.
This is model-level enforcement for declared resource identities. The API does
not yet prove the acting identity with a token or register grants with an
external identity authority.

Grant list filters use principal terminology:

```text
GET /api/control-plane/v1/resource-permission-grants?principalKind=1&principalId=alice
GET /api/control-plane/v1/resource-permission-grants?principalKind=0&principalId=application%3Aapi%2Fidentities%2Fapi-service
GET /api/control-plane/v1/resource-permission-grants?targetResourceId=configuration%3Aapp
GET /api/control-plane/v1/resource-permission-grants/status?targetResourceId=application%3Asql
```

Grant and revoke request bodies carry a `principal` object:

```json
{
  "principal": {
    "kind": 1,
    "id": "alice",
    "displayName": "Alice Local Developer",
    "providerId": "identity:built-in"
  },
  "targetResourceId": "configuration:app",
  "permission": "resources.manage"
}
```

For resource identity principals, `principal.id` is the stable principal ID
derived from the resource identity, while `sourceResourceId` and
`sourceIdentityName` preserve the resource binding that produced it.

Identity provider setup asks the provider to reconcile provider-level
configuration such as OIDC client mappers, admin API reachability, trust
metadata, or other provider-owned bootstrap that is not specific to one
resource identity. Identity provisioning asks the resolved provider to
materialize a declared resource identity and matching grants. Provisioning
status asks the provider for observed state; CloudShell treats that state as
provider-owned rather than persisting it in resource metadata.

The `CloudShell.ControlPlane.Client` package provides the default remote adapter
for the current API shape. A generated OpenAPI client can replace its internal
HTTP calls later without changing shell integrations.

For .NET projects that still use the OpenAPI MSBuild reference flow, keep the
reference in the adapter `.csproj` instead of running ad hoc generator commands:

```xml
<ItemGroup>
  <OpenApiReference
    Include="OpenAPIs/control-plane-v1.json"
    CodeGenerator="NSwagCSharp"
    Namespace="CloudShell.Integrations.ControlPlane.V1"
    ClassName="ControlPlaneApiClient">
    <Options>/GenerateClientInterfaces:true /InjectHttpClient:true /DisposeHttpClient:false</Options>
  </OpenApiReference>
</ItemGroup>
```

For .NET 10 and later, do not depend on
`Microsoft.Extensions.ApiDescription.Client` for new adapter packages. Microsoft
deprecated that package and its `OpenApiReference`/`dotnet openapi` MSBuild
flow. Use generator-specific tooling instead, usually an explicit NSwag MSBuild
target or a committed generated client refreshed by CI.

Recommended NSwag configuration:

```json
{
  "runtime": "Net110",
  "documentGenerator": {
    "fromDocument": {
      "url": "https://control-plane.example.com/openapi/control-plane-v1.json"
    }
  },
  "codeGenerators": {
    "openApiToCSharpClient": {
      "className": "ControlPlaneApiClient",
      "namespace": "CloudShell.Integrations.ControlPlane.V1",
      "injectHttpClient": true,
      "disposeHttpClient": false,
      "generateClientInterfaces": true
    }
  }
}
```

Prefer generating clients into the remote adapter package, not into the shell
host. That keeps shell integrations free from transport details and allows
different adapters to support different control-plane service versions. If an
adapter supports multiple API versions, generate separate clients and namespaces
per version, for example `CloudShell.Integrations.ControlPlane.V1` and
`CloudShell.Integrations.ControlPlane.V2`.

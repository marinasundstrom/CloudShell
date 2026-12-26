# Authentication and authorization

CloudShell uses ASP.NET Core authentication schemes for identity and a common
claims contract for authorization. Authentication and persistence are selected
independently in `CloudShell.Host/appsettings.json`.

Authentication is a hosting concern, not a separate product model. A combined
host can use one ASP.NET Core authentication setup for the shell and Control
Plane. Split hosts should use a shared authority or compatible authentication
abstractions so the UI and Control Plane agree on the caller identity while
still running in separate processes.

## Implementation status

Implemented today:

- ASP.NET Core authentication modes: Identity, dashboard secret, OpenID
  Connect, and external host-provided schemes.
- Claims-based CloudShell authorization for shell, resource-group, and resource
  access.
- Control Plane API protection when `Authentication:Enabled` is `true`.
- A remote `IControlPlane` adapter configured with a Control Plane base URL.
- An opt-in built-in Control Plane token authority for split-hosting service
  credentials.
- Remote Control Plane credentials for no-auth, static bearer tokens, and
  client-credentials tokens.
- Configuration Store and Secrets Vault runtime APIs protected by resource
  identity bearer tokens and resource-permission claims. These service APIs
  accept built-in authority tokens and can be configured to validate external
  OIDC/OAuth JWT bearer tokens through service-bearer validation settings.
- A public-preview `DefaultCloudShellResourceCredential` chain for authored and
  built-in services that need to acquire authentication evidence for their own
  resource identity. The chain supports the workload `CLOUDSHELL_IDENTITY_*`
  environment contract first, then the active local CloudShell profile in
  `~/.cloudshell/config.json` or `CLOUDSHELL_CONFIG_DIR`. See
  [SDK clients](sdk-clients.md) for the lightweight client package,
  language-neutral profile shape, and service-client boundaries.

Direction:

- Resource identity and permissions should work with Microsoft Entra ID
  (Azure AD) through standard OIDC/OAuth validation while also supporting a
  separate development identity server instance for local testing.
- Resource identity provisioning uses the provider-neutral
  `IResourceIdentityProvisioner` contract. A built-in ASP.NET Core
  Identity-backed authority can implement that contract as a reference or
  development provisioner, but resources should continue to bind to CloudShell
  identity metadata and grants so the same model can move to Microsoft Entra ID
  or another provider.
- Protected API resource metadata for services that expose their own direct
  APIs.
- Extend `DefaultCloudShellResourceCredential` with provider-backed sources
  such as managed identity endpoints, federated workload identity, refreshable
  local developer credentials, OS secure-store integration, and external
  credential plugins.
- Optional provider-specific provisioning against systems such as Microsoft
  Entra ID, API gateways, service meshes, mTLS, signed requests, or local
  credential stores.
- Runtime API enforcement by the service or container that owns each API.
- Shared on-premise environments should be able to distinguish ordinary
  resource management from operations that affect the host machine or shared
  platform state. Host-affecting actions such as standalone local filesystem
  volume creation, host path mounts, hosts-file DNS publishing, network setup,
  public endpoint binding, and OS feature enablement should be gated by
  administrator or platform-operator permissions, even when lower-risk resource
  creation remains available to application owners.

See [Resource identity and permissions](resource-identity-and-permissions.md)
for resource identity providers, projected identity bindings, resource
operation permissions, and the current resource operation catalog.

## CLI device authorization

First configure [installation discovery](connections.md). Then enable
`Authentication:CliLogin:Enabled` on the normal installation entry point.
The unauthenticated `GET /api/auth/v1/cli` returns the public client ID,
scope and optional authority. Recovery hosts do not issue credentials.
Use HTTPS and keep device codes, tokens and form bodies out of logs.

### Built-in approval

Use a combined host with the account pages, `Authentication:Mode=Identity`
and `Authentication:BuiltInAuthority:Enabled=true`. Leave
`Authentication:CliLogin:ClientId` unset. Enabling this flow explicitly
authorizes the public `cloudshell-cli` client for `ControlPlane.Access`.
No client secret or password grant is needed. Use a consistent signing key,
issuer and audience for installations with separate destinations.

The CLI requests a code at `POST /api/auth/v1/cli/device`. The user signs
in at `/api/auth/v1/cli/approve`, enters the code from their own terminal
and approves or denies the request. The page checks the Identity cookie,
security stamp and antiforgery token. Approval expires after five minutes.
The CLI polls `POST /api/auth/v1/cli/token` with the separate device code.
The host consumes a decision once, checks the account and issues a
short-lived bearer token with the user's current roles and claims.
The approval queue is in memory on one host, limited to 256 outstanding
requests. Route the three paths to the same instance and rate limit them
at ingress. Restarting that instance cancels pending requests.

### External approval

Set `Authentication:CliLogin:ClientId` to a public client registered for
the OAuth device grant at `Authentication:ServiceBearer:Authority`.
Enable service bearer validation, configure its issuer and audience and
make the provider include that audience in access tokens. Set
`Authentication:CliLogin:Scope` if the default `openid` is insufficient.
Use the exact issuer URL. The CLI reads its OpenID configuration and
requires device authorization, token and verification URLs on that
issuer's origin. Loopback HTTP is for local development only.
The provider owns user authentication, consent and polling policy.

## Authentication modes

Set `Authentication:Mode` to one of the following values.

### Local Identity

`Identity` uses the built-in CloudShell identity authority backed by ASP.NET
Core Identity with the configured persistence provider. It is the default mode.
CloudShell treats email as the local sign-in identifier for this mode, matching
the common shape of ASP.NET Core Identity deployments and third-party account
providers.

```json
{
  "Authentication": {
    "Enabled": true,
    "Mode": "Identity",
    "AllowLocalSetup": true
  }
}
```

When `AllowLocalSetup` is enabled and no users exist, `/account/setup` creates
the first administrator. Keep this option disabled in production after
provisioning accounts.

For a tenant installation use [Tenant console](administration.md#manage-users-in-tenant-console)
to invite users, grant Reader or Contributor access, or suspend a membership.
The first administrator or a trusted host administrator sets up the delegated
tenant administrator role and admission separately.

When CloudShell runs in `Identity` mode, administrators with
`identity.users.manage` can use the shell Users page to create additional local test
users. This is a rudimentary built-in identity-provider surface for local
development and permission-boundary testing. It can assign one built-in role
and basic CloudShell scope claims such as resource-group scope, direct resource
scope, and a single resource-permission claim. It is not the final provider
management model; future identity-provider integrations should use a dedicated
provider/setup surface and provider-neutral hooks.

The built-in identity provider is an authority in its own right. It owns the
CloudShell-facing endpoints, token issuance, local principal projection, and
grant application surface for the built-in provider. It is not limited to local
passwords: because it is based on ASP.NET Core Identity, it can also rely on
upstream third-party sign-in services such as Microsoft Account, Google, or
another ASP.NET Core authentication handler. In that shape, the upstream
provider authenticates the user, ASP.NET Core Identity stores or links the
local user record, and the built-in CloudShell authority projects the resulting
user as a principal that can receive resource grants and appear in activity
logs. Email remains the user-facing login identifier; CloudShell principal IDs
remain provider-owned stable references and should not be treated as login
names.

Username sign-in is an explicit built-in Identity policy, not the default. Set
`Authentication:BuiltInIdentity:AllowUserNameSignIn` to `true` only when the
host intentionally allows local ASP.NET Core Identity usernames as sign-in
identifiers in addition to email addresses. This affects browser sign-in,
built-in authority password-token requests, and in-memory identity users. When
disabled, in-memory user names remain CloudShell principal keys for grants and
directory lookups, while the ASP.NET Core Identity user name and sign-in
identifier stay email-based.

### Dashboard secret

`Secret` presents a dashboard-secret login and creates an administrator
session. Store the secret outside committed configuration.

```json
{
  "Authentication": {
    "Enabled": true,
    "Mode": "Secret"
  }
}
```

Configure the secret with user secrets, a secret store, or an environment
variable:

```bash
Authentication__Secret="replace-with-a-long-random-secret"
```

### OpenID Connect

For a new tenant whose owner and members authenticate through an external
provider while CloudShell assigns roles, follow [signup with OpenID Connect](installation.md#signup-with-openid-connect).
That mode uses the Identity membership store and the dedicated
`/signin-tenant` callback. The following configuration describes direct
portal authentication using an external claims principal.

`OpenIdConnect` works with Microsoft Entra ID (Azure AD) and other OIDC
providers. CloudShell uses an authorization-code flow with PKCE and a local
cookie session.

```json
{
  "Authentication": {
    "Enabled": true,
    "Mode": "OpenIdConnect",
    "RoleClaimType": "roles",
    "OpenIdConnect": {
      "Authority": "https://login.microsoftonline.com/TENANT_ID/v2.0",
      "ClientId": "CLIENT_ID",
      "CallbackPath": "/signin-oidc",
      "RequireHttpsMetadata": true,
      "Scopes": [ "openid", "profile", "email" ]
    }
  }
}
```

Set `Authentication__OpenIdConnect__ClientSecret` through a secure
configuration provider. `MetadataAddress` can be used instead of `Authority`.

Directionally, split-hosting deployments should treat the CloudShell Control
Plane as a protected API resource. Configure the UI host with a Control Plane
credential that can authenticate calls to that API resource. The UI host keeps
its own local sign-in session, then the remote `IControlPlane` adapter asks the
credential for an authentication result when it calls the Control Plane
service.

For OAuth-based deployments, that usually means attaching a bearer token:

```text
Authorization: Bearer <control-plane-access-token>
```

The Control Plane instance validates the credential against the same authority
or trusted authentication abstraction and uses the resulting `ClaimsPrincipal`
with the normal CloudShell authorization policies. The browser should not need
to understand Control Plane credentials when the UI is server-side or
BFF-hosted; the UI server acquires and attaches the authentication metadata on
behalf of the signed-in user.

The credential boundary should follow the Azure SDK pattern: application code
configures a credential object, and transport code asks that credential for a
provider-specific authentication result. Shell views and resource extensions
should not manually build `Authorization` headers or other authentication
metadata.

In Microsoft Entra ID terms, the Control Plane is represented by its own app
registration/API resource, for example `api://cloudshell-control-plane`.
Delegated scopes such as `ControlPlane.Access` or app-only permissions are
defined on that resource. The UI application requests tokens for those scopes;
the Control Plane validates that the token audience is the Control Plane API.
That is the Azure/OAuth implementation of the protected API resource model, not
the only supported shape.

### External ASP.NET Core scheme

`External` tells CloudShell to use schemes registered by custom host code or a
trusted extension:

```json
{
  "Authentication": {
    "Enabled": true,
    "Mode": "External",
    "DefaultScheme": "CustomCookie",
    "ChallengeScheme": "CustomProvider"
  }
}
```

The named authentication handlers must be registered with
`IServiceCollection.AddAuthentication()` before the application is built.
This mode supports providers that aren't OIDC without coupling CloudShell to a
provider-specific package.

## Tenant membership and environment admission

A Control Plane serves one environment of one tenant. To require membership,
add this section alongside enabled authentication on **each** destination.
Use the local environment ID on each host. Omitting the section preserves
existing single-environment behavior.

```json
{
  "CloudShell": {
    "EnvironmentAccess": {
      "TenantId": "acme",
      "EnvironmentId": "test",
      "Members": [
        {
          "Issuer": "https://identity.example.org",
          "Subject": "user-42",
          "EnvironmentIds": ["test"]
        }
      ]
    }
  }
}
```

With this roster on Test and Production, user-42 can enter Test only. The
tenant ID identifies the installation. Membership comes from its configured
roster, never a request parameter. Use distinct token audiences for each
destination. Authentication must be enabled. If service bearer validation is
enabled, configure both issuer and audience explicitly.

`TenantMembership` matches the issuer of the authenticated `sub` or
`ClaimTypes.NameIdentifier` claim and its value exactly, including case.
Ambiguous subjects, multiple identities, anonymous principals and missing
grants deny access. Environment IDs follow catalog syntax and ignore case.
Empty rosters and empty grant lists grant nothing. Duplicate members and
wildcard environment IDs fail startup. Neither email nor administrator roles
establish membership. The shared dashboard secret has no individual subject.

### External provider contract

- OpenID Connect hosts can use the existing OIDC scheme. Preserve the issuer
  on the mapped subject. Built-in bearer tokens retain their validated issuer
  on claims. Local Identity cookies use the issuer on their name identifier.
- For on-premises Active Directory, register a trusted authentication handler
  through [External](#external-aspnet-core-scheme). The host extension owns
  directory authentication and maps a stable directory object ID or SID to
  `ClaimTypes.NameIdentifier` with a directory-specific issuer. Keep the
  issuer and subject consistent across the shell and delegated API identity.
  Do not derive either from user-provided headers or display names. CloudShell
  includes no directory connector or automatic group synchronization.
- The [split WebUI](hosting-model.md#destination-bound-clients) checks access
  before credential resolution. Every client, including CLI and Launchers,
  still needs a caller credential accepted by the selected destination.

The Control Plane checks admission on the management and container app API
groups before handlers run. Explicitly anonymous ingestion endpoints keep
their existing authentication contracts. In-process claims permission checks
also require admission. Existing resource permissions still apply. The
membership snapshot is loaded at startup. Restart affected hosts after roster
changes. There is no live roster update or persisted membership editor yet.

### Live Keycloak delegation

The [split-host sample](../samples/SplitHosting/README.md#keycloak-delegation-check)
includes an opt-in `KeycloakDelegatedTokenProvider` for the
[delegated WebUI adapter](hosting-model.md#delegated-webui-connections).
`AddKeycloakDelegation` registers [server-side sign-in sessions](hosting-model.md#server-side-sign-in-sessions)
for the shell cookie scheme.
The provider checks the mapped name identifier and issuer against the caller
and the configured OIDC authority. It uses the saved sign-in access token as
the subject of a [Keycloak standard token exchange](https://www.keycloak.org/securing-apps/token-exchange).
Each catalog connection profile names the corresponding Keycloak audience.

The confidential shell client must allow standard token exchange and have
access to the target audiences. The sample exchanges on each request. It
does not forward the original token to the Control Plane, use client
credentials as the caller, persist a token cache or refresh an expired
sign-in. Failed exchanges return a sanitized failure. The Control Plane
validates signature, issuer, audience and lifetime, then checks membership
and resource permissions. No new API, permission or Launcher contract is
required.

`LiveKeycloakDelegationTests` exercises a real Keycloak realm, OIDC code flow
with PKCE, the authenticated cookie, Blazor server authentication state and
two independently configured ASP.NET Core test hosts. Alice and Bob sign
in concurrently with separate cookie jars and server-side tickets. Test
admits only Alice and Production admits only Bob. Both environments have a
`cloudshell.network:orders` resource with a different display name. Each user
reads the correct resource and the other destination rejects the stale shell
grant (403). Both destinations reject a valid token issued for the other
audience (401).

The live check opens the resource list on each [routed shell origin](hosting-model.md#environment-bound-shell-routes)
and checks the server-rendered environment label. Both planes register the
same container app ID with different images and replica counts. The test
opens the built-in Deployment and Scale and replicas panes and checks their
destination-specific values. A direct deployment link for Alice on
Production receives 403 without the resource layout. An unmapped origin is
rejected before login. The test transfers the principal into a fresh Blazor server scope
after the HTTP request ends. It verifies delegated calls with no current
HTTP context and rejects reuse after cookie sign-out. The optional
[Chromium check](../samples/SplitHosting/README.md#browser-reconnect-check)
exercises [retained circuits](hosting-model.md#routed-circuit-reconnects).
The HTTP fixture verifies each user sees only their own destination. The
browser fixture additionally admits Alice to Production to test
[guarded switching](hosting-model.md#environment-selection) with live token exchange.

### Delegated session revocation

Signing out of the shell ends the server ticket for that login. Connected
tabs sharing it clear their routed views, including a pending switch dialog.
The browser test keeps an independent Production login for the same subject
open and checks that it remains interactive and survives reload. An offline
browser cannot receive these updates until it reconnects.

The HTTP test follows [live logs](hosting-model.md#delegated-log-streams) from
both Control Planes through separately owned client bundles. After Alice
signs out, her pending read ends and the provider stops. Bob receives another
entry before his own sign-out. Neither test depends on refreshing the page
to terminate access. External provider logout notifications, directory
federation and changes to claims in issued tokens remain separate concerns.
[Destination role changes](#destination-role-changes) can end an admitted stream
while leaving the shell ticket valid.

The live delegation test also changes the destination between shell
configuration, Control Plane read, Control Plane configuration and shell
read. The same client checks default container host settings and shared
tag color capabilities at each step. After revocation, attempts to save
either setting must fail while the UI session remains signed in.

## Hosting-specific authentication

Common and split hosting use the same claims and authorization model, but they
attach identity to requests differently.

| Hosting shape | Authentication configuration | Control Plane calls |
| --- | --- | --- |
| Combined UI and Control Plane | One ASP.NET Core auth setup, usually Identity, Secret, OIDC, or External. | In-process `IControlPlane` calls share the current `ClaimsPrincipal`. |
| Split UI and Control Plane | UI signs users in with the configured provider. Control Plane validates credentials from the same authority or trusted authentication abstraction. | Direction: remote `IControlPlane` calls use a configured credential that attaches the required authentication metadata, commonly `Authorization: Bearer <token>`. |

Keep CloudShell authorization independent from the hosting topology. Roles,
direct claims, resource-group scopes, and resource scopes should be issued by
or mapped from the shared authority, then evaluated by CloudShell in the
Control Plane.

## Control Plane credentials

The remote Control Plane client should model authentication with a credential
abstraction rather than taking raw tokens, API keys, or provider-specific
secrets from UI code. A minimal shape is:

```csharp
public abstract class ControlPlaneCredential
{
    public abstract ValueTask<ControlPlaneAuthenticationResult> AuthenticateAsync(
        ControlPlaneAuthenticationContext context,
        CancellationToken cancellationToken = default);
}

public sealed record ControlPlaneAuthenticationContext(
    Uri Resource,
    IReadOnlyList<string> Scopes);

public sealed record ControlPlaneAuthenticationResult(
    IReadOnlyDictionary<string, string> Headers,
    DateTimeOffset? ExpiresOn = null);
```

Recommended credential types:

- `CurrentUserControlPlaneCredential`: acquires delegated authentication
  material for the signed-in UI user.
- `ClientSecretControlPlaneCredential` or `ClientCertificateControlPlaneCredential`:
  acquires application authentication material for trusted service-to-service
  calls.
- `StaticControlPlaneCredential`: uses configured headers, a bearer token, or
  an API key for local development and tests.
- `ChainedControlPlaneCredential`: tries several credentials in order for
  environment-specific hosting.

The remote adapter owns credential caching and header attachment. Callers
continue to depend on `IControlPlane`; they do not depend on OIDC, OAuth, API
keys, cookies, or credential storage details.

For Azure-compatible providers, the request context should identify the Control
Plane API resource and the required scope on that resource, such as
`api://cloudshell-control-plane/ControlPlane.Access`. Client-credential flows
can request the app permission through the provider's equivalent of the
resource-level `.default` scope. Other providers can map the same abstraction
to their own audience, scope, API key, signed request, or service identity
model.

The built-in remote adapter supports no credentials, static bearer tokens,
client-credentials tokens issued by the Control Plane token authority, and the
shared CloudShell resource credential chain. When configured for
`ResourceCredential` or `CloudShellResourceCredential`, the remote adapter can
use the same workload environment credential or active local profile credential
as other service clients. For opt-in environment connections, the
[delegated WebUI adapter](hosting-model.md#delegated-webui-connections)
binds requests to the signed-in user. The host extension supplies delegated
tokens and owns provider login, refresh, logout and secure storage.

Enable the built-in token authority for the Control Plane instance:

```json
{
  "Authentication": {
    "BuiltInAuthority": {
      "Enabled": true,
      "Issuer": "https://control-plane.example.com",
      "Audience": "cloudshell-control-plane",
      "Clients": {
        "cloudshell-ui": {
          "Secret": "replace-with-secret",
          "Scopes": [ "ControlPlane.Access" ],
          "Roles": [ "CloudShell.Administrator" ]
        }
      }
    }
  }
}
```

Configure the split UI host to request client-credentials tokens:

```json
{
  "CloudShell": {
    "ControlPlane": {
      "BaseAddress": "https://control-plane.example.com",
      "Credential": {
        "Mode": "ClientCredentials",
        "ClientId": "cloudshell-ui",
        "ClientSecret": "replace-with-secret",
        "Scopes": [ "ControlPlane.Access" ]
      }
    }
  }
}
```

If `SigningKeyPem` is not configured, the built-in authority generates an
ephemeral RSA signing key at startup. Configure a persistent signing key for
shared or long-running hosts.

## Protected API resources direction

Access control for independently hosted APIs requires each protected API to
describe how callers authenticate to it. In this context, "resource" usually
means a running service with its own API surface, such as a configuration
service. OAuth providers do that with identity-provider API-resource
registration. Other providers may use service accounts, API keys, signed
requests, mutual TLS, or another authentication contract. The CloudShell
Control Plane is one protected API resource. Other CloudShell-managed services
that expose their own protected HTTP APIs can also declare protected API
metadata.

Do not assume every CloudShell resource registration is also a separately
protected API resource. A CloudShell resource is part of CloudShell inventory
and authorization. A protected API resource is an authentication contract used
for direct calls to a hosted API. A resource needs provider-specific
registration only when callers should authenticate directly to that resource's
API.

For each protected hosted API, provision or configure:

- An API resource identifier or service identity, such as
  `api://cloudshell-control-plane`, `api://cloudshell-resource-{resource-id}`,
  or a provider-specific service name.
- The allowed caller credentials for user calls and service-to-service calls.
- Provider-specific permissions, scopes, roles, keys, certificates, or trust
  relationships.
- The client applications or services allowed to use those credentials.
- The validation settings the hosted API uses, such as issuer,
  audience/resource, accepted scopes or roles, key validation, certificate
  validation, or signed-request validation.

CloudShell should treat protected API registration as a resource capability, not
as a universal requirement. Providers for resources with protected APIs can
surface the required authentication metadata and later automate provisioning
against a provider such as Microsoft Entra ID, an API gateway, a service mesh,
or a local development credential store. Resources that are accessed only
through the Control Plane can rely on Control Plane authorization instead of
being registered as separate protected API resources.

The service that owns the API must enforce its own runtime authentication. If a
resource is implemented as a container, the containerized service is responsible
for validating incoming credentials and applying its API authorization rules.
CloudShell can manage resource registration, lifecycle, endpoint discovery,
dependency wiring, and authentication metadata, but it does not automatically
protect arbitrary HTTP endpoints running inside a resource container.

This section describes the direction for resources that expose their own direct
APIs. Today, CloudShell applies its built-in authorization at the Control Plane
boundary. Configuration Store and Secrets Vault use the shared
`cloudshell.resource-permission` claim evaluator after bearer-token
authentication. Hosts can keep using the built-in authority or configure the
service APIs to trust an external OIDC/OAuth issuer:

```json
{
  "Authentication": {
    "ServiceBearer": {
      "Enabled": true,
      "Authority": "http://localhost:8080/realms/cloudshell",
      "Issuer": "http://localhost:8080/realms/cloudshell",
      "Audience": "cloudshell-services",
      "RequireHttpsMetadata": false
    }
  }
}
```

`Audience` is optional for local or provider-default token shapes, but shared
and production hosts should configure it so the protected service validates
that the token was issued for the intended API resource. `SigningKeyPem` can
be used for local development and tests when OIDC discovery metadata is not
available.

## Help desk account inspection

Assign `CloudShell.HelpDesk` for `identity.users.inspect` on a built-in
Identity host. `IAccountService.InspectUserAsync` accepts one exact email.
The result includes the local roles, confirmation status, lockout status
when supported and environment membership when required. Roles alone do
not describe effective resource access. An inspection never returns claims,
credentials or password reset links.

For a tenant, help desk callers can only find accounts admitted to the
current environment through local Identity. An unknown email and a
nonmember have the same result. Administrators with `identity.users.manage`
can also diagnose missing local membership. Inspection does not grant
directory listing, user creation, resource access, shell configuration or
Control Plane configuration. The host records `inspect-local-user` in
the [access audit](#access-auditing) without logging search text.
External identity providers use their own support tools.

## Administration boundaries

Use separate roles for the UI host and the destination. The built-in
`CloudShell.ShellAdministrator` can inspect and configure shell composition
and publish the organization dashboard. The built-in
`CloudShell.ControlPlaneAdministrator` can inspect and configure shared
destination settings, including the default container host and tag colors.
Neither role grants resource management, operator delegation or environment
admission. Assign independent scopes as needed. The existing wildcard
`CloudShell.Administrator` retains full authority.

In combined hosts the orchestration editor requires Control Plane read
or configuration access. Only configuration access can apply shared
changes. Personal display choices do not rewrite shared orchestration.
Routed shells continue to omit host orchestration. Changes to
[extensions that affect both hosts](extensions.md#activation-authority)
require both configuration permissions. Identity provider setup without
a provisioning resource also needs Control Plane configuration.

A standalone WebUI using `AddCloudShellUi` evaluates shell permissions
from authenticated identities on the UI host. Direct permission claims
and the host's reloadable `Authentication:RolePermissions` apply. A
configured role replaces its shell defaults. Without an override, Reader
and Contributor can read the catalog, and ShellAdministrator and Administrator
can configure it. A custom authorization service takes precedence. Explicit
`Authentication:Enabled=false` retains development bypass unless claim
evaluation is requested. Resource UI hints still defer enforcement to the
destination. Never use a UI hint to authorize a server operation.

Local Identity account listing and creation require `identity.users.manage`
in both the UI and the account service. Treat this as full trust because
creating users can assign wildcard administration and scope claims. Neither
specialized administrator role includes it. First-user setup remains gated
by `AllowLocalSetup` and an empty local store.

When migrating custom roles, explicitly grant `control-plane.read` for
default host inspection or `control-plane.configure` to change it.
Configuration includes inspection of those settings. Shell grants alone
no longer authorize either operation. The destination checks each request.
A UI capability snapshot only controls presentation.

## Roles and permissions

Roles map to permissions through configuration. The default roles are:

- `CloudShell.Administrator`: all permissions and all scopes.
- `CloudShell.ServiceAdministrator` grants [directory inspection, usage and enrollment controls](administration.md#tenant-settings).
- `CloudShell.HelpDesk` grants [individual account inspection](#help-desk-account-inspection).
- `CloudShell.TenantAdministrator` grants membership administration and aggregate usage in the admitted tenant environment.
- `CloudShell.ShellAdministrator` grants shell read and configuration.
- `CloudShell.ControlPlaneAdministrator` grants Control Plane read and configuration.
- `CloudShell.Contributor`: shell read plus resource read, runtime-managed
  resource inspection, observability and usage read, create, and manage permissions.
- `CloudShell.Reader`: shell, resource read, observability read, and usage read
  permissions.

Available permissions are:

- `shell.read`
- `shell.configure`
- `control-plane.read`
- `control-plane.configure`
- `identity.users.inspect`
- `administration.usage.read`
- `service.directory.read`
- `service.tenants.manage`
- `tenant.members.read`
- `tenant.members.invite`
- `tenant.members.manage`
- `identity.users.manage`
- `resource-groups.read`
- `resource-groups.create`
- `resource-groups.manage`
- `resources.read`
- `resources.runtime-managed.read`
- `resources.create`
- `resources.manage`
- `observability.read`
- `observability.logs.read`
- `observability.traces.read`
- `observability.metrics.read`
- `usage.read`
- `CloudShell.Resources/resources/lifecycle/action`
- `CloudShell.Resources/resources/actions/execute/action`
- `CloudShell.Network/networks/reconcileEndpointMappings/action`
- `CloudShell.Network/loadBalancers/applyConfiguration/action`

Resource action permissions use Azure RBAC-style operation names. Standard
lifecycle actions such as start, stop, pause, and restart map to
`CloudShell.Resources/resources/lifecycle/action`. Custom resource actions can
declare a specific operation permission, such as
`CloudShell.Network/loadBalancers/applyConfiguration/action`; otherwise they use
`CloudShell.Resources/resources/actions/execute/action`. `resources.manage`
remains a compatibility superset for resource actions.

Observability permissions gate access to telemetry signal areas. The grouped
`observability.read` permission allows logs, traces, metrics, Dependencies,
Service map, and the telemetry workspace. Signal-specific permissions can be
granted independently with `observability.logs.read`,
`observability.traces.read`, and `observability.metrics.read`. These
permissions do not override resource access: telemetry rows are returned only
for resources the caller can read. Resource-scoped log source metadata, log
reads, and log streams are subject to the same rule. A caller must be able to
read the common logs feature and the owning resource; provider-owned or
artifact-owned log sources without a resource owner are gated by the common
logs permission.

Usage permissions gate access to recorded usage samples, usage statistics,
trend projections, the environment-wide Usage workspace, and resource-scoped
Usage tabs. The `usage.read` permission still respects resource access:
resource-scoped usage is returned only for resources the caller can read.

Resource operation permissions should be documented when they are added. The
current resource-type and resource-class operation catalog is:

| Resource type or class | Action | Permission |
| --- | --- | --- |
| Any resource with standard lifecycle actions | `start`, `stop`, `pause`, `restart` | `CloudShell.Resources/resources/lifecycle/action` |
| Any resource with a custom action and no narrower declared operation | custom action execution | `CloudShell.Resources/resources/actions/execute/action` |
| `cloudshell.network` and `cloudshell.virtualNetwork` | `reconcileEndpointMappings` | `CloudShell.Network/networks/reconcileEndpointMappings/action` |
| `cloudshell.loadBalancer` | `applyLoadBalancerConfiguration` | `CloudShell.Network/loadBalancers/applyConfiguration/action` |

Role permissions and group scopes can be replaced in configuration:

```json
{
  "Authentication": {
    "RolePermissions": {
      "Platform.Reader": [ "resource-groups.read", "resources.read" ]
    },
    "RoleResourceGroups": {
      "Platform.Reader": [ "RESOURCE_GROUP_ID" ]
    }
  }
}
```

The role claim type is configured with `Authentication:RoleClaimType`.

### Lifecycle administration

The destination requires an authenticated principal with
`control-plane.configure` for [lifecycle review and retry](control-plane-api.md#lifecycle-administration).
This includes the Control Plane administrator role. Shell configuration and
resource operator permissions alone grant no access. Each admitted destination
exposes only its own environment and its parent tenant. Grant this permission
only to administrators trusted to invoke the configured tenant preparation.

### Effective resource access

In Resource Manager open **Overview → My access → Check my access**.
The same check appears on **Access control** when that tab is available.
Use **Refresh my access** after a grant change. A new check clears the old
snapshot first. **Hide details** clears the report. The panel loads on demand,
including on hosts without a default resource identity provider.

`IResourceManager.GetEffectiveAccessAsync(resourceId)` reports the current
caller's access at the selected Control Plane. It accepts no subject or scope
override. Missing and unreadable targets yield no report. A group ID and
its decisions appear only when that group is readable.

`ResourceEffectiveAccess` shows the resource access level and separate
permission decisions for reading, managing and the distinct permissions
required by advertised resource actions. Management covers read and action
checks. A visible group's rows cover reading and managing that group and
creating resources in it. These are permission checks. A provider can still
reject an operation or report it unavailable in the current runtime state.

The built-in evaluator uses one version of the role mappings for the report.
A resource-permission claim can grant access directly. Otherwise a matching
permission needs a matching group or eligible resource scope. These can come
from different roles or claims. Only complete matches contribute sources.
The report identifies matching roles, wildcard permission and scope matches,
claim kinds, authorization bypass and management fallback. It omits raw
claims, unrelated roles and unmatched grants. Custom authorization services
report policy decisions without inferred role names.

Reports are transient. Never persist one as a grant or reuse one to authorize
a command. [Inspecting another principal](#scoped-principal-inspection)
requires separate authority. [Declared workload grants](resource-identity-and-permissions.md)
and provider materialization status remain separate.

### Scoped principal inspection

Open **Overview → My access → Check my access** or use **My access** on
the Access control tab. When authorized and a resolver is installed,
**Inspect another principal** appears beneath your own report. Enter
the exact identifier and choose **Inspect access**. The result is a separate
directory snapshot. Changing the identifier, hiding details or refreshing
your own access clears the lookup result. Recheck after changes to grants.

`IResourceManager.InspectResourceAccessAsync(resourceId, identifier)` explains
one directory principal's access to one resource. The caller needs both
`resources.access.inspect` and read or manage access there. The standard
administrator wildcard qualifies. Management alone does not. Authorization
bypass and unsupported policy services cannot inspect other principals.

For example, configure a dedicated destination role and assign it to the
inspector through the trusted identity provider. Group scopes and permissions
combine across the caller's claims and roles. Review all grants, particularly
wildcards, when limiting an administrator to one group.

```json
{
  "Authentication": {
    "RolePermissions": {
      "Orders.Inspector": ["resources.read", "resource-groups.read", "resources.access.inspect"]
    },
    "RoleResourceGroups": { "Orders.Inspector": ["orders"] }
  }
}
```

The destination checks caller scope before lookup and again before returning
a result. Resource-only inspection omits group details. Group decisions
require group read and inspection in that group and group visibility for
the subject. Unknown, unadmitted and unreadable targets give no report.
The check never grants permissions, changes the caller or opens a session.

Identity hosts resolve the exact Identity username using the local user store
and its claims principal factory. External hosts register a scoped
`IResourceAccessPrincipalResolver` from `CloudShell.ControlPlane.Authentication`
on the destination. Resolve one unambiguous directory key using trusted
server configuration. Return one authenticated identity with the issuer,
subject, roles and grants expected by this destination or return null.
No directory credentials or raw claims belong in the client. A provider must
not accept caller-supplied role lists, tokens or directory URLs.

`IsDirectorySnapshot` distinguishes the result from a caller report. Existing
sessions may hold different claims. Account sign-in eligibility and live
token state are outside this check. Reports are transient and limited to
resource and group permissions. CLI and launcher consumers use their own
authorized destination connection.

### Operator access

To delegate read and lifecycle actions on an individual registered resource,
give an administrator `resources.access.manage`, `resources.access.inspect`
and `resources.manage` in the same scope. For group assignments also give
`resource-groups.read` on that group. A role can combine these permissions
with a destination `RoleResourceGroups` entry for the administered group.
The full wildcard administrator already qualifies. Authorization bypass
cannot delegate. The destination checks scope before directory lookup and
again afterwards. Both parties must pass environment admission. A caller
cannot change their own assignment.

`IResourceManager.SetOperatorAccessAsync` accepts a resource ID, exact
directory identifier and grant flag. The target needs no prior resource
access. The directory adapter must provide exactly one authenticated
identity and an unambiguous stable issuer and subject matching sign-in.
Built-in Identity uses the user ID across cookies and newly issued password
tokens. Service clients have a separate namespace. Changes are additive.
Revoking removes only the operator assignment. Effective reports show
`OperatorAssignment` alongside independent claims or role grants. The
assignment covers `resources.read` and the lifecycle action permission,
subject to provider support and state. It supplies no group, management,
custom action, terminal, deployment or workload grant. Existing sessions
observe changes at the next authorization check. Revocation closes that
principal's guarded log sessions so they must authorize again.

In Resource Manager open **My access** on Overview or Access control and
select **Check my access**. An eligible administrator can enter the exact
directory identifier, choose **Grant operator access** or **Revoke operator
access** and confirm the identifier and resource. Editing the identifier
clears pending confirmation. A prior inspection is optional so a first
grant works when no resource report exists. Inspect again to see independent
sources. [Remote clients](control-plane-api.md#change-operator-access)
use the same policy and explicit grant flag.

Each Control Plane owns a private `Data/operator-access-*.json` file under
its data directory. Use one writer per destination and protect the volume
from untrusted writes. Assignments are disabled if their data file would
be inside the web root. The file is partitioned by instance, tenant and
environment. Atomic replacement persists fingerprinted subject/resource
keys and provider/group scope. Keep instance IDs stable across restarts.
A moved resource no longer matches. Reusing the same identifiers in the
original scope can reactivate an assignment, so revoke before removing
or reusing resources or directory identities. No cross-process reload or
automatic orphan cleanup is provided. Private audit operations are
`grant-operator` and `revoke-operator`. Their subject references use
the local identity namespace and user ID or external namespace, issuer
and subject. Denied lookups omit the target identity.

### Group operator access

`IResourceManager.SetGroupOperatorAccessAsync(groupId, identifier, grant)`
uses the same directory, admission, self-assignment and persistence rules
as [individual assignments](#operator-access). The administrator must have
`resource-groups.read`, `resource-groups.manage`, `resources.manage`,
`resources.access.inspect` and `resources.access.manage` across the named
group. Resource-only permissions cannot supply this authority. The group
must exist before and after directory resolution. Wildcard and ungrouped
targets are rejected. Empty groups can receive assignments.

Group operators gain read and lifecycle access to registered resources
currently assigned to that group, including later additions. The assignment
does not confer group administration, group metadata access or implicit
access to unregistered descendants. Current persisted registration takes
precedence over declaration. Direct and group grants are independent.
A report can show both `OperatorAssignment` and `GroupOperatorAssignment`.
Each revocation removes only its own source. Membership changes apply on
the next check. Moving a member through the resource manager closes guarded
log sessions for affected group operators. Revoke before reusing a group ID.

In **My access** on a registered member, check your access and enter an
exact directory identifier. Eligible administrators see separate group
commands labelled with the resource group ID. Review the group scope before
confirming. Editing the identifier cancels the confirmation. Inspect again
to verify the remaining sources. To administer a group with no visible
members use the [group API or client](control-plane-api.md#change-operator-access).
The group command targets the confirmed group even if a member later moves.

Private audit operations `grant-group-operator` and `revoke-group-operator`
use a group reference and omit the resource reference.

### Operator assignment review

In **Settings → Resource Management → Operator assignments** select
**Review assignments**. Compare the original target and subject fingerprint
with your records. Choose **Revoke assignment** on one finding and confirm.
Refresh clears pending confirmation. The screen refreshes automatically
after the command. Use **Hide details** to dismiss the snapshot.
Hosts without Resource Manager settings can use the remote client.

Use [review and revocation](control-plane-api.md#review-operator-assignments)
before reusing identifiers. The destination checks the same administrative
permissions against the original resource or group, even after deletion.
Review excludes the caller's own identified grants. It checks registrations
and declarations independently of inventory visibility. A missing resource,
changed provider or group, or deleted group qualifies. An empty group or
offline provider alone does not. A move never reveals the new group.

New entries also persist a unique assignment ID, original resource and
group IDs and the resolver kind. Review shows a subject fingerprint prefix.
Identity compares fingerprints with current local user IDs, so reusing a
username does not restore access. External resolvers can implement
`IResourceAccessPrincipalResolver.CheckSubjectsAsync` using
`SubjectReference` for trusted principals. Return false only for confirmed
absence. Omitted results, resolver changes and outages leave principal
checks incomplete. Other target checks remain available.

Older files contain only hashes. Existing grants still work. Repeat an
exact grant to attach metadata or revoke it through the ordinary route.
Only administrators with wildcard permissions and wildcard group scope can
review and explicitly revoke an unverified legacy entry. It may still be
active, even for the caller. Removing one retires all guarded operator
streams because the subject is unknown. Back up the private volume before
upgrading. Older binaries cannot read the new format after the first write.

Revocation checks the reason and current authority again and removes only
the reviewed grant version. Restored targets and replacement grants require
a new review. Private audits record `review-operators` and
`revoke-operator-assignment` with a fingerprint of the review scope or
assignment ID. No directory search text is stored.

### Access auditing

The destination Control Plane appends one private record per directory
inspection reaching the domain manager, including unsuccessful attempts.
Self access, transport rejections and directory search text are excluded.
Missing and unauthorized subjects both produce `denied`. Only successful
reports include a subject reference. Directory exceptions produce `failed`.

Entries include UTC start time, event and optional trace IDs, instance,
admitted tenant and environment (otherwise the host environment label),
actor, operation, resource reference and outcome. References are uppercase
SHA-256 hex of a UTF-8 JSON string array serialized with System.Text.Json
defaults. Resource input is the requested ID. Identity inputs are claim
issuer and value for sub, name identifier, client ID or name in that order.
Issuer differences can produce different references across providers.
Treat fingerprints as sensitive. Short identifiers can be guessed.

For `retry-lifecycle`, the resource input is the creation event GUID in
compact lowercase format. The [preparation journal](resource-storage.md#preparation-history)
copies the actor and audit event ID at the start of an authorized manual
execution. Administrators with lifecycle review access can correlate the
attempt with this private record. Rejected requests stay in the private
audit only. Lifecycle permissions do not grant access to the audit file.

Grant and revoke commands record the requested principal (kind name,
provider ID and principal ID) and permission (one string) as references.
The declaration store distinguishes `applied` from `unchanged` under its
lock. This describes declared access only. Provider enforcement can lag or
fail independently. Rejected, invalid and cancelled operations use `denied`,
`failed` and `cancelled`. Disabled authorization uses actor `bypass` and
custom authorization services without caller attribution use `custom`.
Startup declarations and direct store edits bypass command auditing.

The destination compares role permissions and resource group mappings on
options reload. Each added or removed pair produces `add-role-mapping` or
`remove-role-mapping` with a role subject and either a permission or group
reference. Each reference uses one invariant uppercase string. Ordering,
duplicates, case changes and initial configuration produce no records.
The actor is `configuration`. Use the configuration provider's history to
identify the editor. This records changes to mappings, even when overlapping
grants leave effective access unchanged.

The built-in host appends to `Data/access-audit.jsonl` under
`CloudShell:DataDirectory` (defaults to the content root). Give each process a private writable volume outside served paths,
restrict directory permissions and arrange rotation and retention. New Unix
files request mode 0600. Register a thread-safe singleton `IAccessAuditSink`
before Control Plane setup for centralized storage. Writes are synchronous
and best effort. A failed append logs only an error with the event ID and
preserves the operation result. No resource event, client API or UI exposes
the trail. Tamper protection and guaranteed delivery remain host concerns.

### Destination role changes

The registered claims authorization service reads `Authentication:RolePermissions`
and `Authentication:RoleResourceGroups` from the current options on each
decision. A host configuration provider must signal reload. Each resource
check uses one version for both permission and scope. Changing the destination
mapping does not sign out the caller or change another Control Plane.

Grants are additive. Removing one mapping cannot remove access still allowed
by another role, a default grant or an explicit claim. Use a custom role for
a fully configurable permission list. Issued claims, including seeded role
claims, require reissuance to change. Restart the host for changes to the
authentication pipeline, claim interpretation or tenant roster.

The live Keycloak check replaces the Test reader's wildcard group scope
with an unrelated group. The same bearer token gets 404 for the hidden
resource. The same manager returns no resource and omits it from inventory.
An open [log stream](observability.md#log-session-authorization) ends at the
provider and a new session cannot select the source. Restoring the mapping
permits a fresh stream and reads without signing in again.

The operations inventory refreshes every five seconds on a connected tab.
A role change may leave earlier results visible until refresh. Views without
polling need a new read. No general push notification clears already rendered
data or reverses a command that has been dispatched.

## Permission evaluation modes

CloudShell supports four authorization modes. Use the same model for the UI
and Control Plane API so behavior stays consistent in combined and split
hosts:

| Case | Configuration | Behavior |
| --- | --- | --- |
| Permissive local development | `Authentication:Enabled=false` and `Authentication:EvaluateClaimsWhenDisabled=false` | No authentication fallback policy is installed, the Control Plane API is unauthenticated, and CloudShell allows all shell, resource, resource-action, and observability operations. |
| Local permission-boundary testing | `Authentication:Enabled=false` and `Authentication:EvaluateClaimsWhenDisabled=true` | ASP.NET Core authentication remains disabled, but CloudShell evaluates the supplied mock authenticated principal's permissions, scopes, and resource grants. |
| Built-in identity | `Authentication:Enabled=true` and `Authentication:Mode=Identity` | CloudShell uses the built-in ASP.NET Core Identity-backed provider. This is useful for local team testing, simple self-hosting, and gradual identity adoption with in-memory or persisted users. |
| External identity | `Authentication:Enabled=true` with the configured external schemes and role claim mapping | CloudShell evaluates claims from the host's identity provider, such as OIDC/OAuth, Entra ID, Active Directory federation, or another host-integrated authority. |

In-memory users and programmatic grants are test data for the built-in identity
path. They do not turn authorization on by themselves; authorization is
enforced only when authentication is enabled, or when a local test explicitly
sets `EvaluateClaimsWhenDisabled` and supplies a mock authenticated principal.

For the early local development loop, disable authentication and treat the
environment as fully trusted. When you need to prove user boundaries, enable
the built-in provider with in-memory users or use the disabled-authentication
claim-evaluation mode in tests. When the Control Plane or UI is placed on a
shared host, keep `Authentication:Enabled=true` and either continue with the
built-in provider or integrate the host with an external identity provider.
Request-bound resource operations are still audited as user activity in the
permissive local development mode. Without an authenticated principal, the
Control Plane records the generic actor `user`; background work without an HTTP
request remains system activity unless the caller supplies an explicit actor.

## Direct claims

Identity providers can issue permissions and scopes directly:

| Claim type | Value |
| --- | --- |
| `cloudshell.permission` | A permission name or `*` |
| `cloudshell.resource-group` | A resource-group ID, `__ungrouped` for the default group, or `*` |
| `cloudshell.resource` | A resource ID or `*` |

Access requires both an operation permission and a matching scope. A direct
resource claim can grant access to one resource without granting access to its
entire group. Creating resource groups requires wildcard resource-group scope
because the new group ID doesn't exist before creation.

Shell configuration permissions are global. `shell.read` allows a user to view
shell configuration surfaces such as the extension catalog. `shell.configure`
allows a user to change global shell composition, including enabling or
disabling user-managed extensions subject to the
[shared provider checks](extensions.md#activation-authority).

Resources inherit access from their registered root resource or resource group.
Unauthorized registrations are filtered before Resource Manager builds the
resource tree, and write operations are checked again in secured store
decorators.

## Disabling authentication

For isolated development only, set `Authentication:Enabled` to `false`.
Authorization services then allow all operations and no authentication
fallback policy is installed. This also makes the Control Plane API
unauthenticated, so do not use this setting for shared or production hosts.

Local permission-boundary tests can opt into claim evaluation without enabling
the full ASP.NET Core authentication pipeline by setting
`Authentication:EvaluateClaimsWhenDisabled` to `true` and supplying a mock
authenticated `ClaimsPrincipal` through the host or test context. In that mode,
CloudShell evaluates the normal permission, resource-group, resource, and
resource-permission claims instead of allowing every operation. Leave this
disabled for the simplest early-development loop.

Programmatic resource identity declarations are part of the resource model, not
only an unauthenticated development feature. Resources may declare concrete
identity bindings or state that they require an identity whose provider-specific
details are resolved later. When authentication is disabled, CloudShell does not
enforce token-based authorization, but resources can still project identity
bindings for local testing, templates, provider wiring, and UI inspection. A
mock or development identity provider can project deterministic subjects,
scopes, and claims before the same resource is later wired to Microsoft Entra
ID or another production provider.

Resource identity providers can be registered in host configuration. A
`Required` identity binding resolves to `DefaultProviderId`; when exactly one
provider is registered, that provider is the implicit default.

```json
{
  "ResourceIdentity": {
    "DefaultProviderId": "identity:entra",
    "Providers": [
      {
        "Id": "identity:entra",
        "Name": "Microsoft Entra ID",
        "Kind": "Oidc",
        "Settings": {
          "Authority": "https://login.microsoftonline.com/{tenantId}/v2.0",
          "Audience": "api://cloudshell-control-plane"
        }
      }
    ]
  }
}
```

### Graph identity setup runtime

`cloudshell.identity-provisioning` uses the shared host runtime adapter registered
by `AddBuiltInResourceModelRuntimeAdapters`. Its `identity.provisioning.setup`
action requires `ResourceIdentityProvisioningOperationPermissions.ProvisionIdentities`.
The adapter calls the public-preview `IResourceIdentityProviderSetupCoordinator`
host contract in a scope; Control Plane's `ResourceIdentityProviderSetupService`
implements that contract and delegates to `IResourceIdentityProviderSetupHandler`.
Custom graph adapters remain supported and are not overwritten by registration.

The host must register an identity provider definition whose
`ProvisioningResourceId` matches the setup resource. If the resource supplies
`identity.providerId`, it must match that attached provider. Omitting the ID uses
the uniquely attached provider. A wizard declaration does not create an OIDC
server, invent provider credentials, or authorize reassignment to another
provider. Credentials and setup-specific settings stay in host/provider
configuration. Development and production use the same contract; deployment-specific
handlers decide how native clients, roles and audiences are reconciled.

Unknown/mismatched attachments, absent coordinators or setup handlers, and failed
setup return errors rather than success. Unexpected setup exceptions are converted
to safe diagnostics without their messages; cancellation propagates. Provider
handlers must return only non-secret diagnostics, be safe to retry, and honor
cancellation. Setup is explicit, not performed during resource registration.
The API and remote UI invoke the same resource operation; no UI-host runtime
assumptions or transport changes are introduced. Runtime readiness is not persisted
as a successful setup merely because the declaration exists.


The shared setup coordinator is live-tested against an isolated Keycloak 26.2
container using the ThirdPartyIdentity sample handler. The test creates a test
realm/client, invokes setup twice and verifies exactly one realm-role mapper.
This verifies backend reconciliation, not a complete interactive sign-in flow.
The sample handler suppresses response bodies and exception details in setup and
status diagnostics. Its development bootstrap conventions are not a production
identity-server deployment policy; production hosts supply their own securely
configured handler and credentials.

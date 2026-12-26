# Installation connections and contexts

An installation URL is a trusted entry point. A context selects one
installation ID, optional tenant, environment and authenticated principal
under that URL. The principal reference uses the destination's
[access audit fingerprint](authentication-and-authorization.md#access-auditing).
It identifies the account behind the credential, including shared service
accounts. Treat this metadata as sensitive.

## Host configuration

A Control Plane using [environment admission](authentication-and-authorization.md)
automatically advertises its own environment at its root. The default
installation ID is `default`. Set an explicit stable `CloudShell:Installation:Id`
to distinguish replacement installations. An authenticated standalone
host without tenancy can opt in by setting both this ID and
`CloudShell:EnvironmentId`. It advertises just that environment.
Local unauthenticated runs need no directory.

For a team, choose one tenant Control Plane to serve the installation
URL. Configure its existing `CloudShell:EnvironmentAccess` membership
for all environments it should advertise, and add the following settings.

```json
{
  "CloudShell": {
    "Installation": {
      "Id": "engineering",
      "Environments": {
        "test": "environments/test",
        "production": "environments/production"
      }
    }
  }
}
```

Set the same installation ID on each destination. Route the mounts through
a trusted HTTPS reverse proxy to their respective Control Planes, stripping
the mount prefix and preserving authorization and context headers. An empty
mount selects the root. Paths consist of identifier segments separated by
slashes. Never route a mount to a workload. Use one credential trust domain
across the directory and destinations. Different audiences requiring token
exchange and cross-origin publication remain outside this transport.
Browser [environment routing](authentication-and-authorization.md) continues
to use its own approved shell origins and delegated credentials.

## API and authorization

- `GET api/control-plane/v1/installation` returns a `CloudShellInstallation`
  with installation ID, tenant ID, actor and candidate environment IDs and
  mounts. The directory uses the caller's membership even if the caller
  cannot use the directory host's own environment. Recovery hosts require
  local admission first. No candidates means access denied.
- `GET api/control-plane/v1/connection` returns the destination's
  `CloudShellConnectionIdentity` after authentication and local admission.
  Both responses prohibit caching. No tokens or internal connection
  profiles are published.
- Context clients send `CloudShell-Context` with
  `installationId/tenantId/environmentId/actor` (empty tenant for standalone).
  The destination rejects mismatches with 403. This is a precondition.
  Normal authentication, environment and operation permissions still apply.
  Direct clients can omit the header. Discovery grants no resource access.

## .NET client

Use `CloudShellInstallationClient` from `CloudShell.ControlPlane.Client`
with a trusted URL and a caller-specific `ControlPlaneCredential`.

```csharp
var installation = new CloudShellInstallationClient(new Uri("https://team.example.org/"), credential);
var available = await installation.ListAsync(cancellationToken);
var selected = available.Single(c => c.Identity.EnvironmentId == "test");
using var connection = await installation.ConnectAsync("test", selected, cancellationToken);
var groups = await connection.ControlPlane.ListResourceGroupsAsync(cancellationToken);
```

The client verifies each candidate against its own Control Plane and omits
unreachable or denied destinations. Both the directory and the destination
must agree on exact identity, including identifier casing. Use HTTPS
(loopback HTTP for development). Relative mounts stay under the installation
base path. Redirects and cookies are disabled.

Pass the saved `CloudShellContext` as the expected selection when reopening a
connection. Reconnect rediscovers the mount and checks identity again.
Dispose each independent `BoundControlPlaneEnvironment` after use.
Launchers and other SDKs should follow the same checks, scope and disposal
rules. Local launchers continue to own their foreground host.

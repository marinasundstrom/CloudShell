# Split Hosting Sample

This sample runs the Control Plane and CloudShell UI in separate ASP.NET Core
processes.

Run the Control Plane first:

```bash
dotnet run --project samples/SplitHosting/ControlPlane/CloudShell.SplitHosting.ControlPlane.csproj
```

Then run the UI:

```bash
dotnet run --project samples/SplitHosting/UI/CloudShell.SplitHosting.UI.csproj
```

The Control Plane listens on `http://localhost:5095`. The UI listens on
`http://localhost:5096` and registers `IControlPlane` through the remote
`CloudShell.ControlPlane.Client` adapter.

This sample keeps the UI host itself unauthenticated, but protects the Control
Plane API. The Control Plane enables the built-in token authority and registers
a local `cloudshell-split-ui` client. The UI remote adapter uses the
client-credentials flow to acquire a bearer token before calling the Control
Plane API.

The configured client secret is for local development only. Use a secret store
or environment variable for shared hosts.

Shell environment preferences such as theme and collapsed navigation are saved
through the remote Control Plane settings adapter because the UI sample sets
`Shell:EnvironmentSettings:Storage` to `ControlPlane`. In this sample, the Control
Plane stores them in its local `Data/environment-settings.json` file under the identity
represented by the UI's Control Plane credential.

## Resource graph coverage

The split Control Plane exposes `cloudshell.network:split-sample`, a network resource
projected through the Resource Definitions bridge. The separate UI host renders
it through the remote Control Plane client, which keeps this sample useful for
validating Resource Manager projections before changing public API or client
contracts.

The Control Plane now exposes only the Resource Definitions-backed network. The
old direct Resource Manager comparison record and comparison toggle have been
removed from this sample. The smoke test uses the sample as a remote-client
switch-readiness gate: the UI must render the resource through the remote
adapter, and the Control Plane API must not need a legacy Resource Manager
network record for the projection to appear.

## Keycloak delegation check

Run this opt-in integration test from the repository root with Docker running.

```bash
dotnet test CloudShell.Sample.Tests/CloudShell.Sample.Tests.csproj --filter FullyQualifiedName~LiveKeycloakDelegationTests
```

The test imports a disposable realm into Keycloak 26.2 on a random loopback
port. Two independent HTTP clients visit the login form and follow the
CloudShell callback using generated credentials. The test keeps both sessions
active while reading the same resource ID from two in-process Control Planes.
Alice can read Test and Bob can read Production. Each must be denied at the
other destination, even when the shell grants access to both.

The test removes its container and temporary files on exit. The loopback HTTP
exception is limited to the development fixture. Use HTTPS on shared hosts.

The [provider](UI/KeycloakDelegatedTokenProvider.cs) demonstrates how a host
can call `AddKeycloakDelegation(membership)` alongside the environment catalog
and connection factory. Supply the authenticated ticket in the user's scope,
the Blazor authentication state and the OIDC authority, client ID and secret
from server configuration. Configure each connection profile as a distinct
Keycloak audience. Keep the ticket bound to one signed-in session. See the
[delegation contract](../../docs/authentication-and-authorization.md#live-keycloak-delegation)
for the trust boundary and limitations. The default sample still runs with
its existing service credential.

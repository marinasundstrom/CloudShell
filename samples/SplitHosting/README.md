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
and connection factory. It enables server-side cookie sessions.
Supply Blazor authentication state and the OIDC authority, client ID and secret
from server configuration. Configure each connection profile as a distinct
Keycloak audience. Sign-out ends the binding for that login. See the
[delegation contract](../../docs/authentication-and-authorization.md#live-keycloak-delegation)
for the trust boundary and limitations. The default sample still runs with
its existing service credential.

## Routed shell

To opt into [environment-bound routes](../../docs/hosting-model.md#environment-bound-shell-routes),
serve the UI over HTTPS on a distinct host name per environment. Add this
configuration to the UI, alongside the [membership roster](../../docs/authentication-and-authorization.md#tenant-membership-and-environment-admission)
for the tenant. Supply the confidential client's secret through server-side
configuration at `Authentication:OpenIdConnect:ClientSecret`.

```json
{
  "Authentication": {
    "Enabled": true,
    "Mode": "OpenIdConnect",
    "OpenIdConnect": {
      "Authority": "https://identity.example.org/realms/team",
      "ClientId": "shell"
    }
  },
  "CloudShell": {
    "EnvironmentRoutes": {
      "test": "https://test.shell.example.org",
      "production": "https://production.shell.example.org"
    },
    "EnvironmentConnections": {
      "DefaultEnvironmentId": "test",
      "Environments": [
        { "Id": "test", "DisplayName": "Test", "BaseAddress": "https://test.api.example.org", "ConnectionProfile": "test" },
        { "Id": "production", "DisplayName": "Production", "BaseAddress": "https://production.api.example.org", "ConnectionProfile": "production" }
      ]
    }
  }
}
```

Register each origin's exact `/signin-oidc` callback with Keycloak and enable
standard token exchange to the two audiences. Configure each independent
Control Plane with its own environment ID, roster, issuer and bearer audience.
Preserve the public scheme and host at trusted proxies. The sample rejects
unmapped origins before starting login. Visit `/resources` on either origin.
Give a test user membership on the UI and both Control Planes to see the
[environment menu](../../docs/hosting-model.md#environment-selection). Select
Production to open its inventory in a fresh circuit. Each host has a separate
cookie and can require sign-in. Without the route map the original local sample
remains active.

## Browser reconnect check

The optional Chromium test needs Docker and Playwright's Chromium browser.
From the repository root, build with the optional test dependency and install
the browser once if it is missing.

```bash
dotnet build CloudShell.Sample.Tests -p:BrowserTests=true
pwsh CloudShell.Sample.Tests/bin/Debug/net11.0/playwright.ps1 install chromium
dotnet test CloudShell.Sample.Tests -p:BrowserTests=true --no-build --filter "Category=BrowserIntegration"
```

The fixture runs a temporary HTTPS shell on loopback with an ephemeral
certificate and a disposable Keycloak realm. It opens the container app
Deployment pane, interrupts the WebSocket and checks the same circuit
becomes interactive again. A second interruption sends the admission
check to the wrong Control Plane. The pane must disappear. After reloading
at the correct destination, the test exercises guarded switching, including a
refused destination, a retained edit, a narrow dark viewport and keyboard return.
Signing out of Test in another tab must clear both the Deployment pane and a
pending switch in a separate editor tab. The independent Production login
must still work. The [HTTP fixture](../../docs/authentication-and-authorization.md#delegated-session-revocation)
also verifies cancellation at both ends of an active log stream.
Both fixtures exercise [destination role changes](../../docs/authentication-and-authorization.md#destination-role-changes)
while the shell ticket stays active. The browser inventory should clear and
repopulate on the same connection when Test group access is removed and restored.
The browser checks [My access](../../docs/authentication-and-authorization.md#effective-resource-access)
on Orders, refreshes after losing access and retries after restoration. The
HTTP fixture checks the matching reader role and group scope at the destination.
Production alone maps Alice's inspector role. The fixture supplies a test
directory entry for Bob alongside the live Keycloak sign-in. Chromium verifies
[scoped inspection](../../docs/authentication-and-authorization.md#scoped-principal-inspection),
clearing a previous result and losing inspection authority without signing out.
The test directory is not a Keycloak directory connector.
The default test build does not require Playwright.

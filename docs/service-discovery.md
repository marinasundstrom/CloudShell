# Service Discovery

CloudShell currently supports developer service discovery for local
development and descriptor-based orchestration. This is the Aspire-compatible
per-application configuration shape used by
`Microsoft.Extensions.ServiceDiscovery`, not the future managed or
network-level service discovery resource capability.

## Current Model

Applications declare endpoint references with `WithReference(...)`.
Executable applications and container apps also opt in with
`WithServiceDiscovery()`. ASP.NET Core project resources enable the same
mapping automatically when `WithReference(...)` is used, although keeping
`WithServiceDiscovery()` in a sample declaration can make the intent explicit.

When the application starts, CloudShell projects endpoints from referenced
resources into environment variables that bind to the .NET configuration
`services` section:

```text
services__<resource-name-or-id>__<endpoint-name-or-scheme>__0=<endpoint-address>
```

For example, a resource named `Sample App Settings` with an `settings` endpoint
can be projected as:

```text
services__sample-app-settings__settings__0=http://localhost:5138/api/configuration/stores/configuration%3Asample-app/settings
```

CloudShell emits names based on both the referenced resource display name and
resource ID, normalized to lower-case dash-separated service names. Endpoint
keys are emitted from both the endpoint name and protocol when they differ.
Process-only endpoints are not projected.

Application Resource Manager overview pages show the developer service
discovery references that will be projected for this local/programmatic flow,
including their aliases and the first environment variable names that bind
those aliases to concrete endpoint addresses.

Developer service discovery variables are generated from application
references, not from lifecycle dependencies. Use `WithReference(...)` when a
local development application should receive Aspire-compatible endpoint
configuration for another resource. Use `DependsOn(...)` when the resource
graph needs startup ordering. A resource can use both relationships.

The Resource model POC follows the same split. Graph-backed ASP.NET Core
project resources use provider-owned `project.references` `ResourceReference`
values to derive service discovery variables at runtime. Their `DependsOn`
collection remains the optional explicit startup-ordering signal for
orchestrators and should not be used as the discovery relationship.

Developer service discovery is one addressing layer in CloudShell. Concrete
endpoint addresses, topology-scoped reachability, Aspire-compatible developer
service discovery aliases, future managed network-level discovery names, and
DNS/name mappings have different uses; see
[Networking](networking.md#addressing-layers) for the shared terminology.

## Application Requirements

CloudShell injects the configuration values, but application code that wants
Microsoft's logical URI resolution must reference and enable Microsoft's
service discovery package:

```xml
<PackageReference Include="Microsoft.Extensions.ServiceDiscovery" Version="10.4.0" />
```

```csharp
builder.Services.AddServiceDiscovery();
builder.Services.ConfigureHttpClientDefaults(http =>
{
    http.AddServiceDiscovery();
});
```

After that, `HttpClient` instances created through `IHttpClientFactory` can use
logical service URIs such as:

```csharp
builder.Services.AddHttpClient("settings", client =>
{
    client.BaseAddress = new Uri("https+http://sample-app-settings");
});
```

Use the service name by itself when the referenced resource has a single
reachable HTTP endpoint or when the protocol alias is enough. This is the
preferred shape for the Settings and Secrets sample:

```text
https+http://sample-app-settings
```

Use Microsoft's named-endpoint host shape only when the application must select
a specific endpoint from a multi-endpoint resource:

```text
https+http://_<endpoint-name>.<service-name>
```

For example, `_settings.sample-app-settings` selects the `settings` endpoint on
`sample-app-settings`. It is valid, but it is noisier than necessary when the
service name alone already resolves to the intended endpoint.

Applications can also read the projected endpoint value directly from
`IConfiguration`. CloudShell provides a small helper in
`CloudShell.Configuration`:

```csharp
var endpoint = builder.Configuration.GetResourceUri("sample-app-settings", "settings");
```

The helper only reads configuration. It does not replace Microsoft's service
discovery package when the application wants `HttpClient` logical URI
resolution.

## Identity And Authorization

Developer service discovery only locates endpoints. It does not authenticate
the caller and does not grant access.

Configuration Store, Secrets Vault, and other protected services should be
treated like any other referenced service:

- `WithReference(...)` and developer service discovery locate the service
  endpoint in the local/programmatic flow.
- `WithIdentity(...)` or `RequireIdentity()` assigns the calling resource
  identity.
- Resource grants such as `ReadSettings` or `ReadSecrets` authorize the identity
  against the target resource.

The current Configuration Store and Secrets Vault SDK clients still support
service-specific endpoint variables such as `CLOUDSHELL_CONFIGURATION_*` and
`CLOUDSHELL_SECRETS_*`. Those variables are a local development integration
path for the first client slice. They are separate from the resource identity
credential variables and should not be treated as the long-term discovery
model.

## Future Network-Level Discovery

The current model is per-application configuration projection. It works well
for local development, ASP.NET Core project resources, executables, and
descriptor-based orchestrators such as Docker Compose.

The managed or on-premise network-level model should be a resource capability
owned by the networking layer. It should allow services inside a host network
or virtual network to resolve CloudShell resources without CloudShell tracking
programmatic application references or projecting per-application environment
variables. That future capability should complement this developer flow, not
reinterpret resource identity or lifecycle dependencies as endpoint discovery.

The first manual proof lives in the HostVirtualNetwork sample. It declares
virtual-network-scoped private endpoint mappings such as
`http://10.42.0.10:80` and `http://10.42.0.11:80` on different resources, then
maps DNS names to those endpoint mappings through a CoreDNS zone-file provider.
That sample intentionally requires explicit resource model configuration; it
does not yet auto-assign addresses or create discovery names for every service.

## Explicit observed endpoint selection

C# resource and launcher builders support `WithEndpointReference(target, network,
mappingId, alias)`. It writes `discovery.endpointReferences`, a collection of
`alias`, `target` (resource reference and endpoint name), `network` (resource
reference), and `mappingId`. This is separate from ordinary resource references
and does not add startup dependencies. Aliases use ASCII letters/digits and single
hyphens, with a maximum length of 63 characters.

ASP.NET Core, JavaScript, Java, Go, and Python discovery resolvers consume current
`IResourceEndpointMappingObservationSource` observations for these references.
`ResourceEndpointSelectionResolver` matches target resource/endpoint, network ID,
and mapping ID exactly (case-insensitive). Missing, ambiguous, or invalid HTTP(S)
addresses fail resolution instead of falling back to local connectivity. Addresses
with user information, query strings, or fragments are rejected by this initial
HTTP discovery contract. Diagnostics do not echo rejected addresses.

The selected URL is projected as `services__<alias>__<observed-scheme>__0`.
Ordinary references retain their existing behavior. Alias collisions fail instead
of overwriting another value. Resolution occurs at startup: subsequent URL changes
require consumer restart/reconciliation. Provider observation sources must withdraw
disconnected mappings and must never return credential-bearing URLs.

This is the foundation for [development tunnels](proposals/networking/development-tunnels.md).
The [Dev Tunnels observation/runtime provider](resources/development-tunnels.md)
implements this contract for temporary sessions. Dedicated Resource Manager
authoring remains pending. All five launcher languages now provide convenience helpers. Generic resource
serialization carries the new attribute; no new HTTP endpoint is introduced.

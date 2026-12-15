# Load Balancers

Use a load balancer resource when the user wants gateway-level control over
stable routing and a provider should materialize the actual proxy or gateway
configuration. Load balancers project as `cloudshell.loadBalancer` resources.

For the normal single-instance application case, prefer the container app's
own endpoint. A replicated container app with an HTTP or TCP endpoint needs an
ingress/load-balancing strategy so traffic can be distributed across
instances. The endpoint remains owned by the container app. In single-instance
mode the container binds it directly; in replicated mode an ingress or load
balancer binds that endpoint on behalf of the app. That strategy can be
app-owned ingress when a provider supports it or an explicit load balancer
resource when the user wants gateway-level control.

The resource is intentionally provider-neutral. The first provider is Traefik
in file-provider mode, but the resource model does not require Traefik, Docker,
or a container app implementation.

Do not use a load balancer merely because a container app exists. A normal
single-instance container app owns and binds its endpoint directly. A replicated
container app can use provider-managed app ingress without creating a
user-authored load balancer. Create a load balancer when the routing surface is
itself something the user wants to manage: shared front doors, host/path/TCP
rules, custom domains, TLS policy, backend pools, or routes across more than
one stable target.

For related resource types, see [Container apps](container-apps.md),
[Application resources](application-resources.md), and the
[Load Balancer Resource Proposal](../proposals/networking/load-balancer-resource.md).

## Resource Shape

A load balancer has:

- a provider name, such as `traefik`
- an optional host resource where provider-owned infrastructure should run
- public entrypoints, such as HTTP 80, HTTPS 443, or TCP 5432
- routes that map host/path/TCP rules to stable resource targets

Routes target resources and their projected endpoints. A route can also specify
a raw target port as an authoring convenience. Endpoint references remain the
preferred stable contract for single-app targets because the container app
endpoint can already represent app-owned ingress over one or more replicas.
Port-based routes remain useful for advanced provider-owned routing scenarios.
When a user intentionally models a `cloudshell.service` resource, the load
balancer can target that Service endpoint as a shared frontend. This supports
advanced/manual topologies such as a Service over several web application
instance resources, where the Service represents the replica set or service
unit and the load balancer owns public routing to it. Load-balancer route
resolution expands a Service target to its configured target resources when a
matching Service definition is available, so providers receive concrete backend
targets instead of only the Service endpoint.

When a provider materializes a container app through Docker Compose,
Kubernetes, or another runtime, the orchestrator-specific service, ingress, or
backend is implementation detail of the container app. It is not a separate
CloudShell resource target. CloudShell routes should continue to target the
stable container app or another stable Resource Manager artifact; providers map
that target to their own service, backend, or endpoint model.

```csharp
var dockerHost = resources
    .AddDocker("sample-host")
    .WithDisplayName("Sample Container Host");

var webApp = resources
    .AddContainerApplication("web", "nginx:1.27-alpine")
    .WithDisplayName("Web App")
    .WithEndpoint("http", targetPort: 80, port: 5080, protocol: "http");

var apiService = resources
    .AddContainerApplication("api", "traefik/whoami:v1.10")
    .WithDisplayName("API Service")
    .WithEndpoint("http", targetPort: 80, port: 5081, protocol: "http")
    .WithReplicas(3);

var postgres = resources
    .AddContainerApplication("postgres", "postgres:16-alpine")
    .WithDisplayName("Postgres")
    .WithEndpoint("postgres", targetPort: 5432, port: 55432, protocol: "tcp")
    .WithEnvironment("POSTGRES_PASSWORD", "cloudshell")
    .WithEnvironment("POSTGRES_DB", "cloudshell");

var certificates = resources
    .AddSecretsVault("edge-certificates")
    .WithSeed(seed => seed.Certificate(
        "EdgeTls",
        "local-development-pem-or-pfx",
        contentType: "application/x-pem-file"));

var lb = resources
    .AddLoadBalancer("public")
    .UseProvider("traefik")
    .UseContainerHost(dockerHost)
    .ExposeHttp(80)
    .ExposeHttps(certificates.Certificate("EdgeTls"), 443)
    .ExposeTcp(5432);

lb.MapHost("app.local", webApp, port: 80);
lb.MapPath("api.local", "/v1", apiService, port: 80);
lb.MapTcp(5432, postgres, targetPort: 5432);
```

`AddLoadBalancer("public")` normalizes to `load-balancer:public`.

## Provider And Host

The provider selects the implementation, such as Traefik, Nginx, HAProxy, Envoy,
or a custom on-premise controller. The host selects the runtime or control
boundary where provider-owned infrastructure is materialized.

Use "container host" for the selectable CloudShell host resource and
"container runtime" for the implementation capability behind that host. Avoid
using "engine" as a CloudShell abstraction except for product-specific wording
such as Docker Engine.

Eligible container-host resources should advertise the `container.host`
resource capability. Resource Manager uses that capability to populate
load-balancer host selection, with type-based fallback only for older or
provider-specific host resources that do not advertise the capability yet.

`UseContainerHost(...)` is optional. If omitted, provider execution should
resolve the configured default container host or provider-preferred host. When
a provider runs in a container, that implementation container is provider-owned
runtime state or a child resource, not a user-authored container app.

Load balancers expose lifecycle status only when a runtime provider manages
provider-owned infrastructure for them. File-provider or logical load balancers
can still expose apply/configuration actions, but they omit `State` because the
resource itself is not a running service.

Future provider-owned runtime resources, such as implementation containers or
replicas created for a stable load balancer, should be inspectable as
implementation details and can be hidden from the normal Resource Manager view
by default. Use the cross-cutting
[provider-created and runtime-managed resource](../runtime-managed-resources.md)
contract for source, management mode, visibility, ownership, and cleanup
metadata.

## Resource Manager

The generated Resource Manager views show:

- load-balancer provider and selected host attributes
- entrypoint, HTTP route, and TCP route counts
- the route table in the overview and resource blade
- dependencies on the selected host and target resources
- an `Apply load balancer configuration` resource action when routes exist

Users can create a load balancer from Resource Manager with **Add resource**,
then selecting **Load Balancer**. The add view also supports a resource-type
deep link:

```text
/resources/add?type=cloudshell.loadBalancer
```

The first UI registration slice supports the Traefik provider, optional
container-host selection, HTTP/HTTPS/TCP entrypoints, and initial HTTP or TCP
routes to an existing resource endpoint or raw target port.
When HTTPS is enabled, the add and update views can bind the HTTPS entrypoint
to a certificate from a graph-backed Secrets Vault in the same resource group.
Resource Manager lists certificate metadata only and writes the typed
`certificateRef` back to the load-balancer entrypoint; certificate payloads
stay in provider-owned vault state.

For graph-backed load balancers, the apply action is executed through the
provider-execution boundary. The Control Plane dispatches a load-balancer
configuration-apply instruction with the resource graph snapshot, and the
registered `ILoadBalancerConfigurationApplier` for the selected provider
resolves the route targets and writes provider-owned configuration. If no
configuration applier is registered, apply fails with a provider-execution
diagnostic instead of reporting a silent no-op success.
Resource Manager also projects the apply operation as unavailable with that
same reason before dispatch, so a missing load-balancer provider package is a
readiness problem rather than a successful no-op.

Load-balancer setup validates route shape before persisting the resource:
entrypoint names and route IDs must be unique after normalization, routes must
reference a declared entrypoint, HTTP routes must use HTTP/HTTPS entrypoints,
TCP routes must use TCP entrypoints, and exact duplicate route matches on the
same entrypoint are rejected.
HTTPS entrypoints can declare a `certificateRef` that points at a
`secrets.vault` certificate. Validation ensures certificate references are only
used on HTTPS entrypoints and that the referenced vault exists with the Secrets
Vault resource type. Certificate payloads remain in the vault; load balancer
resources store only the reference metadata.

C#, TypeScript, Go, and Java launchers expose the same authoring convention:
declare a Secrets Vault certificate with the vault seed builder, retrieve it
with the vault's `Certificate(...)`/`certificate(...)` reference helper, and
pass that reference to the load balancer HTTPS entrypoint builder.

Resource action capabilities evaluate the same provider context used by apply
and lifecycle execution. If the selected provider, host resource, route target,
target endpoint, or route match cannot be resolved cleanly, Resource Manager
can show the reason before the action is invoked.

## API Projection

Load balancer entrypoints and routes are part of the normal resource response:

```http
GET /api/control-plane/v1/resources/load-balancer%3Apublic
```

The response includes `loadBalancerEntrypoints`, including HTTPS
`certificate` reference metadata when present, `loadBalancerRoutes`, and normal
hypermedia `resourceActions`. Applying provider configuration uses the
advertised resource action URL:

```http
POST /api/control-plane/v1/resources/load-balancer%3Apublic/actions/applyLoadBalancerConfiguration
```

No separate load-balancer API group exists yet. A resource-type-specific API can
be added later if load balancers need a richer domain command surface than the
generic Resource Manager action model.

## Traefik Provider

`CloudShell.Providers.Traefik` supports file-provider mode and optional
provider-owned Docker runtime mode. Applying the load balancer writes Traefik
dynamic configuration from CloudShell routes. When runtime container management
is enabled, the provider also starts a Traefik container on the selected Docker
host and attaches it to the same default Docker network used by the default
container-app runner.
The provider supports:

- HTTP routers using `Host(...)` and `PathPrefix(...)`
- TCP routers using `HostSNI(...)`
- HTTPS routers using vault-backed PEM certificates on HTTPS entrypoints
- HTTP services with target URLs

Traefik certificate materialization currently requires PEM content containing
certificate and private-key blocks. PFX/P12 certificates may be stored in the
vault, but applying a Traefik-backed load balancer with a PFX/P12 certificate
returns a resource diagnostic until provider-specific PFX materialization is
implemented.
- TCP services with target addresses

When an HTTPS entrypoint has a certificate reference, Resource Manager resolves
the certificate through the protected Secrets Vault runtime before invoking the
Traefik provider. The provider writes provider-owned `.crt` and `.key` files
under the configured dynamic configuration directory and references those files
from Traefik dynamic configuration. Certificate payloads are not copied into
the load balancer resource, logs, or diagnostics, and delete cleanup removes
the generated certificate files with the load balancer configuration.

The standalone Traefik load-balancer provider does not currently consume
container app session-affinity intent when it writes route configuration.
Cookie affinity for replicated container apps is enforced by the local
container-app runtime's app-owned Traefik ingress bridge, not by this shared
load-balancer provider path.

Configure the output directory when registering the provider:

```csharp
cloudShell.AddTraefikProvider(options =>
{
    options.DynamicConfigurationDirectory = "Data/traefik";
    options.ManageRuntimeContainer = true;
});
```

For Docker-backed container apps, prefer port-based routes when Traefik is
running as a container. The provider can then route to convention-named
container app instances on the shared Docker network instead of host-published
`localhost` ports.

## Sample

The `samples/LoadBalancer` project declares a selected container host, real
public container images for web/API/Postgres targets, a three-replica API
container app, and a Traefik-backed public load balancer. Running the sample
normally enables Traefik runtime container management. Its smoke test disables
runtime container startup and verifies the generated Traefik dynamic
configuration file, including Docker-network backends for the web app, API
replicas, and Postgres.

Run it with:

```bash
dotnet run --project samples/LoadBalancer/CloudShell.LoadBalancer.csproj
```

Start the target container apps from Resource Manager, then invoke **Apply load
balancer configuration** on the public load balancer. The HTTP routes match
configured host names:

```bash
curl --resolve app.local:80:127.0.0.1 http://app.local/
curl --resolve api.local:80:127.0.0.1 http://api.local/v1/get
```

The `samples/CertificateLoadBalancer` project focuses on certificate
consumption. It declares a Secrets Vault with a self-signed development PEM
certificate, exposes a Traefik HTTPS entrypoint with that certificate
reference, and routes `secure.cloudshell.local` to an Nginx container app.

```bash
dotnet run --project samples/CertificateLoadBalancer/CloudShell.CertificateLoadBalancer.csproj
```

## Current Limits

The current implementation focuses on the stable resource contract, Traefik
file-provider output, and Docker runtime startup for the sample path. It does
not yet provide:

- provider configuration preview in the UI
- editing multiple load-balancer routes after creation
- full structured validation diagnostics before applying routes
- provider-managed runtime probes and richer host diagnostics
- TLS issuer/renewal flows, PFX materialization, and TLS certificate
  materialization in providers other than Traefik
- weighted backend pools, traffic splitting, provider-observed replica health,
  or dynamic backend membership beyond the current requested replica count

### Traefik runtime container identity

Managed Traefik containers use
`cloudshell-<environment>-<resource-name>-<identity>-ingress` and carry CloudShell
resource, role, and environment/instance labels. Start, stop, and delete discover
current or legacy containers and verify ownership before changing runtime files
or removing a container. Discovery errors, duplicate matches, and missing or
conflicting ownership labels stop the action. Older unlabeled containers must be
explicitly reconciled before they can be managed; names are not ownership proof.
Existing runtime network and host selection behavior is unchanged. See
[Naming conventions](../naming-conventions.md#backing-containers).

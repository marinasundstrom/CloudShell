# Container Hosts

Container hosts are placement/control boundaries for container-backed runtime
work. They are not the user-facing application resource and they are not the
runtime container instances that implement an app.

The [Remote Docker Hosts proposal](../proposals/containers/remote-docker-hosts.md)
tracks Docker host registration, provider-owned persistence, and discovery work.

## Concepts

CloudShell keeps these concepts separate:

| Concept | Purpose |
| --- | --- |
| Stable resource | User-facing resource such as a container app, SQL Server, load balancer, or Docker host. |
| Container host | Placement boundary that can run container-backed runtime work. |
| Runtime state | Provider-owned containers, helper services, generated config, container IDs, and transient status. |

Docker, Podman, Apple Container, and WSL Container use OCI-compatible images.
OCI compatibility supplies the portable image/artifact baseline; it does not
define a shared host-management API. Container lifecycle commands, inspection
and state output, builds, networking, volumes, logs, monitoring, and host
readiness remain provider capabilities behind the container-host boundary.

The generic graph-backed host type is `cloudshell.container-host`. Docker hosts
can also project as `docker.host` when the Docker provider owns a concrete
host resource. `docker.host` is Docker-specific; `cloudshell.container-host`
is the generic host boundary that providers can reference without binding
directly to Docker.

## Resource Model Shape

The built-in generic container-host provider uses:

- Resource type: `cloudshell.container-host`
- Provider id: `container-host.reference`
- Resource class: `Infrastructure`

Current attributes:

| Attribute | Meaning |
| --- | --- |
| `infrastructure.kind` | Defaults to `containerHost`. |
| `container.host.kind` | Host family such as `Docker`, `Podman`, `AppleContainer`, `WslContainer`, `DockerCompatible`, `Kubernetes`, `Process`, or `Custom`. |
| `container.host.endpoint` | Non-secret endpoint display/connection value, defaulting to `unix:///var/run/docker.sock`. |
| `container.registry` | Default registry, defaulting to `docker.io`. |
| `container.host.default` | Boolean marker for default host selection. |
| `container.host.serviceHost` | Optional IP address or DNS name for clients of published services. |
| `container.host.portBindAddress` | Optional IP address on the Docker host on which to publish ports. |

Current capability markers:

| Capability | Meaning |
| --- | --- |
| `container.image` | Host can run image-based container workloads. |
| `container.build` | Host can build or materialize images from local context/project input. |
| `storage.mount.filesystem` | Host can materialize filesystem-backed volume mounts. |

The generic host also exposes the `container.host.inspect` operation. Runtime
behavior remains provider-owned; the generic host provider is primarily a
resource model and descriptor bridge today. Type registration projects the
operation, but it remains unavailable until a Container Host inspector is
registered, and direct provider-execution calls return a missing-inspector
diagnostic instead of succeeding as an empty no-op. Docker-specific
`docker.host` inspection follows the same boundary with its own Docker Host
inspector.

## Host Descriptor

Runtime resolution uses `ContainerHostDescriptor`, not provider-specific
resource internals. The descriptor contains:

- host id and display name
- `ContainerHostKind`
- endpoint
- default-host marker
- default registry
- optional registry credentials
- `CredentialsAvailable`
- non-secret metadata
- advertised host capabilities
- optional service hostname and port bind address

`ContainerHostDescriptor` is projected through
`ResourceOrchestrationDescriptor` using the resource type
`cloudshell.container-host`. The Control Plane resolver reads that descriptor
when selecting a host for container-backed work.

Credentials and transport details that are secret or provider-specific must
remain behind provider contracts. They must not be stored in platform
registration state, resource attributes, diagnostics, logs, or exported
templates.

## Resolution

Consumers use `IContainerHostResolver`. A resolution request includes:

- target resource id
- optional resource group id
- explicit host resource id
- preferred host id
- required host capability

The resolver order is:

1. Explicit host id from the resource or operation.
2. Preferred host id from the caller/orchestrator context.
3. Configured default hosts from `IContainerHostProvider`.
4. Graph-backed default host resources projected through orchestration
   descriptors.
5. Failure with a default-host-missing diagnostic.

Before a host is accepted, the resolver verifies:

- the host resource exists when selected by id
- the host resource is running when it came from the Resource Manager graph
- credentials are available
- the required capability is advertised

Current failure reasons are:

- `HostNotRegistered`
- `DefaultHostMissing`
- `HostUnavailable`
- `RequiredCapabilityMissing`
- `CredentialsUnavailable`
- `UnsupportedWorkload`

These failure reasons feed action capability diagnostics and preflight checks.
They should be shown as actionable Resource Manager reasons instead of leaked
provider exception text.

## Programmatic Authoring

`ResourceGraphBuilder.GetContainerHost()` lazily creates the default generic
host only when something needs it:

```csharp
var host = resources.GetContainerHost();

resources
    .AddContainerApplication("api")
    .WithImage("team/api:dev")
    .UseContainerHost(host);
```

The default authored resource is:

- resource id: `cloudshell.container-host:default`
- name: `default`
- display name: `Default container host`
- host kind: `Docker`
- endpoint: `unix:///var/run/docker.sock`
- registry: `docker.io`
- default marker: true

Use `AddContainerHost(...)` when a graph should declare an explicit generic
host. Docker-specific host resources and remote Docker behavior remain
provider-specific.

Local runtime helpers set the host family and a non-secret local endpoint
identity without implying Docker compatibility:

```csharp
var apple = resources.AddContainerHost("apple").UseAppleContainer();
var wsl = resources.AddContainerHost("wsl").UseWslContainer();
var podman = resources.AddContainerHost("podman").UsePodman();
```

These helpers author placement intent. Apple Container has a built-in adapter
for the currently supported acceptance subset, but it becomes operational only
when the Apple `container` service is installed and running. WSL Container
still requires its provider-native runtime adapter.

## Runtime Adapters

Command-backed providers implement `IContainerHostCommandAdapter`. The adapter
owns runtime identity, executable selection, provider-native argument shape,
output interpretation, and process environment. Docker and Podman have
built-in adapters for their currently supported command surfaces. Apple
Container has a built-in adapter for image-backed, single-replica container
apps: create/remove, isolated network attachment, loopback port publication,
state and label inspection, logs, and cleanup. The Apple adapter consumes the
Apple CLI's JSON inspection shape rather than treating it as Docker output.

There is no implicit Docker adapter for WSL Container, Kubernetes, process,
custom, or other provider-native hosts. Selecting one of those hosts without
its adapter produces an actionable unavailable reason before process dispatch.
This prevents Docker-only flags, environment variables, output templates, and
status assumptions from leaking across host families.

Command adaptation is an incremental execution seam, not the final runtime
contract. Providers should move lifecycle, image, networking, storage, logs,
monitoring, and readiness behavior toward typed provider-owned runtime
operations so they can report unsupported capabilities without parsing a
different runtime as if it were Docker.

The first typed runtime surface is `IContainerHostRuntime`. It accepts
owner-scoped runtime handles and typed specifications for:

- network ensure/remove
- container run/start/remove and in-container execution
- environment variables, labels, mounts, arguments, and published ports
- logs with bounded tail/before intent
- inspection normalized into container state, labels, and named IPv4/IPv6
  network attachments

`CommandContainerHostRuntime` maps that surface through the selected Docker,
Podman, or Apple command adapter. Managed containers receive
`cloudshell.owner-resource-id`; typed inspection rejects a container with a
different or missing owner label. This is an internal provider integration
contract today, not a general-purpose user-facing container API.

## Networking And Host Integration

The portable contract is application endpoint and connectivity intent, not a
particular network command or DNS implementation. A host provider owns the
translation to its native network operations and reports unsupported paths
before lifecycle dispatch where possible.

CloudShell owns:

- isolated runtime networks and names that it creates for CloudShell workloads
- requested loopback port publication and runtime endpoint discovery
- CloudShell-owned ingress/service routing, reconciliation, and bounded cleanup
- capability and readiness diagnostics for connectivity paths required by a
  workload

The machine administrator owns:

- runtime installation and service enablement
- privileged DNS, packet-filter, firewall, and machine-route configuration
- exposure beyond the local machine and organization-wide network policy

CloudShell application lifecycle operations must not elevate privileges or
silently modify machine-wide network policy. Provider setup can explain the
smallest required administrator action when an application requests a path
that depends on it.

The current Apple Container acceptance path publishes a container port on the
IPv4 loopback interface and verifies host-to-container HTTP access. Apple also
makes container IPs reachable from the host and isolates custom networks from
one another. Its documented reverse path, from a container to a loopback-bound
host service, requires an administrator-created local DNS mapping such as
`host.container.internal`; CloudShell does not create that privileged mapping.
Apple's custom networks also do not currently resolve peer containers by bare
name. Multi-replica ingress and service-to-service communication must therefore
use provider-reported runtime endpoints or an explicitly configured DNS
capability rather than assuming Docker network aliases. See Apple's
[networking](https://github.com/apple/container/blob/main/docs/networking.md)
and [host integration](https://github.com/apple/container/blob/main/docs/host-integration.md)
documentation.

Docker, Podman, and Apple live acceptance now also launch an isolated peer container,
inspects the application's provider-reported private IPv4 attachment, and
performs HTTP over that network. This proves the portable endpoint-observation
path across all three host families. Podman uses the Docker-compatible typed
mapping while retaining its own executable, host selection, and readiness
boundary. On macOS, the Podman installer can place the CLI at
`/opt/podman/bin/podman` without adding it to `PATH`; a host descriptor can use
`cloudshell.executable` metadata to select that executable explicitly.

### Docker service connectivity

Docker commands and the published services have separate network paths. For
the implicit host, set `CloudShell:Docker:Endpoint`, `ServiceHost`, and
`PortBindAddress` under `CloudShell:Docker` in the Control Plane configuration.
All three are optional. With no endpoint configured, the Docker CLI uses its
normal environment and active context. CloudShell can infer a service hostname
from a network endpoint, including an SSH context. Use `ServiceHost` when the
SSH name is an alias, when the engine sits behind a proxy, or when clients
reach services through a different route. For a local port forward, set it to
`localhost`.

Published ports default to `127.0.0.1` for local sockets, loopback endpoints,
and unknown transports. A non-loopback SSH, TCP, HTTP, or HTTPS Docker endpoint
instead defaults to `0.0.0.0` (all IPv4 interfaces), or `::` when the endpoint
contains an IPv6 address. This applies to explicit hosts and endpoints discovered
from the Docker CLI environment or active context. Service hostname overrides
do not change this transport-based decision. Resolution is per workload's selected
host: implicit/default local and multiple explicit remote hosts can coexist in
one graph without sharing service hostnames or publication defaults. The implicit
host follows Docker CLI selection unless configured otherwise; an explicitly
local host can still be selected when the CLI's default context is remote.

An explicit `PortBindAddress` always wins. Set it to a specific remote interface
to restrict publication, or to `127.0.0.1` when using a tunnel (with `ServiceHost`
set to `localhost`). Remote defaults expose published ports on the host's network
interfaces; CloudShell leaves firewall rules and routing to the administrator.
No DNS lookup is used to guess an interface address on the remote machine.

An explicit graph host carries its own settings:

```csharp
var host = resources.AddContainerHost("sql-host")
    .UseDocker("ssh://docker-host.example.com")
    .AsDefault(false)
    .WithServiceHost("sql-host.example.com")
    .WithPortBindAddress("192.0.2.10");

resources.AddSqlServer("database").UseContainerHost(host);
```

The container application, SQL Server, and RabbitMQ command runtimes use the
selected host for lifecycle commands and publication. Clients, readiness
checks, and endpoint projections for those resources use the effective service
hostname for loopback or unspecified endpoint requests. An application that
declares its own non-loopback hostname retains it. Existing containers must
be recreated to pick up changes to their port bindings. Docker bind mounts
still refer to paths available to the selected daemon.

Launchers and language SDKs can emit the optional attributes on the existing
host resource definition. The Control Plane uses the workload's host
dependency and keeps the authored values in the graph. Endpoint mappings on
the existing resource API carry client addresses, which allows remote clients
and UI extensions to use the same addresses. Use non-secret values in host
attributes and keep credentials in Docker's transport configuration.

## Default host settings

Settings → Resource Management → Default container host edits shared Control Plane
settings through `IDefaultContainerHostSettingsManager`. It is not a per-user
preference. Choose a runtime kind and optional endpoint, service hostname, and
port bind address. Automatic defaults mean Docker with no endpoint override, so
its CLI environment/context remains authoritative. Other runtime kinds require
an endpoint and an installed command adapter; choosing a kind does not install
or enable a runtime.

The Control Plane persists saved values in `Data/container-host-settings.json`
under its configured data directory. `CloudShell:ContainerHost` configuration
wins per field over saved values; Docker also honors the existing
`CloudShell:Docker` endpoint/connectivity keys. The UI shows effective values and
locks fields supplied by configuration. Reset clears saved overrides and retains
configuration overrides. Explicit graph hosts and programmatically registered
host providers keep their precedence over implicit-host settings.

`IDefaultContainerHostSettingsProvider` supplies the effective defaults to runtime
command plans and implicit-host orchestration descriptors. Saving changes later
operations, not existing containers: stop workloads using the implicit host first.
The manager rejects changes while known dependent workloads are active. It does
not migrate workloads or reconfigure remote firewall rules. Untracked external
containers are outside that guard.

The API exposes GET/PUT `/api/control-plane/v1/container-host-settings`, with the
same domain settings, effective/saved snapshot, configuration field names, and
validation result. Reads require `control-plane.read` or `control-plane.configure`.
Only `control-plane.configure` permits writes. Snapshots expose `canConfigure`
for the signed-in destination caller.
The remote client adapter uses this API, so split UI hosting edits the Control
Plane's settings. UI read-only mode disables writes. Endpoint passwords, HTTP
userinfo, query parameters, and fragments are rejected; SSH usernames are allowed.
Keep runtime credentials in provider transport configuration. Validation messages
do not echo endpoint input.

Launchers, SDKs, and alternative UI extensions should use this manager/API for
shared defaults and host resource definitions for explicit placement. Settings
apply to the built-in command runtime and descriptor paths; they do not retrofit
unrelated provider-native Docker clients with connection settings.

## Runtime Boundaries

Container hosts select where provider-owned runtime work can be materialized.
They do not make runtime containers the stable deployment target.

Examples:

- A container app owns image, endpoint, replica, revision, and ingress intent.
  The selected host materializes runtime replicas for that app.
- A SQL Server resource can omit an explicit host and let its builder use the
  default container host. The SQL runtime adapter materializes a Docker
  container and storage-backed bind mount behind the SQL Server resource.
- A load balancer resource can select a host for provider-owned Traefik
  runtime infrastructure while the load balancer remains the stable resource.

Provider-owned runtime state such as container IDs, generated configuration
files, transient health, and host credentials stays behind provider/runtime
contracts. Providers may project runtime-managed child resources for
inspection, but those are not the authored stable resource. See
[Provider-created and runtime-managed resources](../runtime-managed-resources.md)
for the source, management, visibility, ownership, and cleanup rules.

## Provider Parity

A new host provider should define:

- a resource type or configured host provider that can produce a
  `ContainerHostDescriptor`
- non-secret resource attributes for durable host facts
- private handling for credentials and transport details
- capability markers for image, build, and filesystem mount support where
  applicable
- resolver diagnostics for missing host, unavailable host, missing capability,
  and unavailable credentials
- provider-owned runtime integration for materializing containers, helper
  services, logs, monitoring, cleanup, and storage mounts
- OCI image/reference behavior where the provider advertises
  `container.image`, without presenting OCI compatibility as management API
  compatibility
- Resource Manager projection that keeps host placement understandable without
  exposing secrets

Do not require Docker-compatible operations for every host provider. Apple
Container, WSL Container, Kubernetes, systemd, or an appliance-backed host can satisfy the generic
placement contract while exposing provider-specific runtime behavior behind
its own adapter.

## Launcher And Language Parity

Launchers and language SDKs should preserve the same authoring model:

- emit `ResourceDefinition`/`ResourceTemplate` shapes, not runtime container
  commands
- use the default host only when the graph needs container-backed work
- expose explicit host selection when a resource supports placement
- keep registry credentials and host credentials out of serialized templates
- call the Control Plane or CLI apply path instead of bypassing Resource
  Manager host resolution

C#, TypeScript/JavaScript, Java, and future language launchers should converge
on the same resource model shape even if their fluent builder names differ.

## Known Gaps

- The generic container-host provider is currently a supporting graph resource
  and descriptor bridge, not a full standalone host runtime implementation.
- Docker, Podman, and the bounded Apple Container acceptance subset are the
  concrete command-backed runtime paths. Remote Docker host registration and discovery remain
  partially implemented and tracked separately.
- Apple Container image-backed single-replica lifecycle, state/label/network
  inspection, logs, loopback publication, isolated peer communication, and
  cleanup have live integration coverage. Proactive readiness diagnostics,
  builds, monitoring, storage, multi-replica ingress, stable service discovery,
  and container-to-host service access remain to be implemented as typed
  capabilities.
- Podman shares the Docker-compatible typed runtime mapping and has live
  coverage for image-backed lifecycle, state/label/network inspection, logs,
  loopback publication, isolated peer communication, and cleanup against a
  macOS Podman machine.
- WSL Container can be authored and resolved as a distinct host family, but
  its provider-native runtime adapter and integration coverage remain to be
  implemented.
- Rich host readiness diagnostics for provider-specific conditions, such as
  unsupported ingress, unavailable volume materialization, or runtime-specific
  credential brokers, still need more provider work.
- Host-oriented naming is mostly in place, but Docker-specific runtime class
  names remain where the concrete implementation still owns Docker behavior.


### Default backing-container names

Built-in container apps and Configuration Store, Secrets Vault, and Device Registry
backing services use the shared [backing-container convention](../naming-conventions.md#backing-containers).
Name discovery is host-native metadata inspection. It includes stopped containers
and does not create host groups. Backing services reuse existing owned legacy or
current names after restart; conflicts or unavailable discovery prevent creation
and removal. Existing containers are not renamed merely for presentation.

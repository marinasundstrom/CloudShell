# Orchestration and Deployments

## Staged Docker replacements

For fixed-size HTTP apps on a local Docker host, reserve two nonoverlapping
loopback port ranges on the destination before starting the app. Each range
needs one port per replica. Use an app-specific ingress directory and a
declared HTTP startup, readiness or health check. For example, configure
a two-replica app in the existing local Docker runtime registration.

```csharp
options.AddApplication("application.container-app:orders", "", runtime =>
{
    runtime.ReplicaProbePortStart = 21000;
    runtime.AlternateReplicaProbePortStart = 22000;
    runtime.IngressConfigurationDirectory = "Data/orders-ingress";
});
```

With the default replacement policy, the Docker bridge starts the next
image in the inactive slots. It probes every replica directly for up to
30 seconds in parallel. One failed replica prevents the switch. The bridge
publishes the new Traefik configuration atomically and copies it into
Traefik's watched directory inside the container so Docker Desktop file
notifications are reliable. The default Traefik image supplies the required
shell, cp and mv commands. An HTTP success must carry the new opaque
`X-CloudShell-Route` response header before the old group can retire.

If the published route fails its checks, callers can see errors during
the probe window. Before switching, the bridge saves a copy of the
serving configuration inside the ingress container. On failure it restores
the host file and moves the local backup back into place inside Traefik.
This avoids rereading a newly replaced bind mount during rollback. The
bridge checks the old route identifier and HTTP status again. The orchestrator removes the failed group
by label. The accepted template still contains the requested digest.
Compare [desired and serving revisions](resource-templates.md#deployment-revisions)
in Resource Manager or the CLI. Inspect the diagnostics and submit a corrected digest. Runtime replica
metadata follows the route recorded in `dynamic.yml`. Keep that file
with the destination and leave its generated header intact.

This opt-in path covers HTTP image replacements with at least two replicas.
Plan capacity for both groups. Use the published ingress port for traffic.
The mechanism does not drain existing connections, reverse application
data changes or monitor for failures after a successful rollout. Demand
scaling and direct lifecycle restarts have separate behavior. Without an
alternate range, Docker keeps the existing in-place replacement behavior.

## Resource-action lifetime

The registered in-process Control Plane gives each resource action its own service
scope. It resolves the executor while the caller's authentication context is
available and retains the scope until dependency startup and action execution
finish. Reloading the WebUI or disposing its circuit therefore does not dispose
the providers and graph readers used by an in-flight action. Explicit caller
cancellation is still honored. Both the caller and the operation scope must
authorize the requested action before it can run. Resource-change events are
forwarded to current subscribers on the originating manager.

Providers should keep action work within the awaited action task. Detached work
must not retain scoped services after that task completes. Custom authorization
services must resolve caller identity from the host's authentication context when
created in the operation scope. This does not persist operations across host
termination or replace startup reconciliation.

## Resource definitions and runtime materialization

CloudShell separates user-authored resource state from runtime materialization.
Users and tools author `ResourceDefinition` entries, usually grouped in a
`ResourceTemplate`. Resource Manager validates and accepts those definitions
into the resource graph. Providers and orchestrators then turn accepted state
into running processes, containers, networks, routes, volumes, and other
runtime artifacts.

An orchestrator deployment is an internal runtime materialization record. It is
not the user-facing template format and should not replace `ResourceTemplate`
or `ResourceDefinition` authoring.

## Boundary

The current boundary is:

```mermaid
flowchart TD
    Definition["ResourceDefinition apply<br/>user or UI intent"] --> Graph["Resource graph<br/>accepted resource state"]
    Graph --> Resource["CloudShell resource<br/>for example container app"]
    Resource --> Provider["Resource provider<br/>plans runtime intent"]
    Provider --> Coordinator["Resource Manager deployment coordinator"]
    Coordinator --> Deployment["Orchestrator deployment<br/>desired runtime state"]

    subgraph ResourceManager["Resource Manager"]
        DeploymentService["Deployment service<br/>records apply attempt"]
        Orchestration["Orchestration service<br/>selects orchestrator"]
        DeploymentHistory["Deployment history<br/>attempts, status, actor"]
        RevisionHistory["Environment revisions<br/>materialized outcomes"]
        Reconciliation["Replica group reconciler<br/>keeps active slots aligned"]
    end

    subgraph Orchestrator["Selected orchestrator"]
        Service["Orchestrator service<br/>runtime boundary"]
        Routing["Routing or loader<br/>service endpoint"]
        ReplicaGroup["Replica group<br/>requested replica slots"]
        Slot1["Replica slot 1<br/>stable position"]
        Slot2["Replica slot 2<br/>stable position"]
        SlotN["Replica slot N<br/>stable position"]
        Replica1["Runtime resource<br/>slot occupant"]
        Replica2["Runtime resource<br/>slot occupant"]
        ReplicaN["Runtime resource<br/>slot occupant"]
    end

    Deployment --> DeploymentService
    DeploymentService --> DeploymentHistory
    DeploymentService --> Orchestration
    Orchestration --> Service
    Service --> Routing
    Service --> ReplicaGroup
    ReplicaGroup --> Slot1
    ReplicaGroup --> Slot2
    ReplicaGroup --> SlotN
    Slot1 --> Replica1
    Slot2 --> Replica2
    SlotN --> ReplicaN
    Orchestration --> RevisionHistory
    RevisionHistory --> Reconciliation
    Reconciliation --> ReplicaGroup
```

Resource definitions describe desired resource state. Orchestrator deployments
describe runtime work derived from accepted resource state.

Runtime resources materialized from deployment work remain ordinary resource
projections when identity is useful for diagnostics, relationships, scoped
health, logs, traces, metrics, or cleanup. The source/management/visibility
contract for those projections is defined in
[Provider-created and runtime-managed resources](runtime-managed-resources.md).

For example, a container app image or replica-count update starts as a
`ResourceDefinition` change. After that state is accepted, the container app
provider can describe the required runtime deployment. Resource Manager applies
that deployment through the selected orchestrator and records the result.

## Current Contracts

The internal orchestration contracts live in the Resource Manager abstractions:

- `ResourceOrchestratorDeployment`
- `ResourceOrchestratorDeploymentSpec`
- `ResourceOrchestratorRevision`
- `ResourceOrchestratorDeploymentApplyResult`
- `IResourceOrchestratorDeploymentProvider`
- `IResourceOrchestratorDeploymentApplier`
- `IResourceOrchestratorDeploymentCoordinator`
- deployment applied, failure, and tear-down provider hooks

A provider can opt into `IResourceOrchestratorDeploymentProvider` when accepted
resource state implies runtime work. The provider describes the deployment; it
does not own deployment locking, revision numbering, history recording, or
post-apply cleanup. Those concerns belong to the Resource Manager deployment
path.

## Deployment Records

The Control Plane records deployment attempts through
`IResourceOrchestratorDeploymentStore`. The current in-memory store records:

- deployment id
- orchestrator id
- source resource id
- service id
- runtime revision id
- deployment status
- start/completion timestamps
- trigger and cause
- message or error
- environment revision data
- replica-group data
- deployment definition snapshot

The public read model is `ResourceDeploymentRecord`, exposed through
`IResourceDeploymentManager`.

The Control Plane API exposes deployment history through:

```http
GET /api/control-plane/v1/deployments
```

Supported query fields are source resource id, deployment id, orchestrator id,
and maximum record count. The remote Control Plane client maps this endpoint
back to `IResourceDeploymentManager.ListResourceDeploymentsAsync(...)`.

The relationship between desired state, deployment apply, and the environment
revision is:

```mermaid
flowchart LR
    desired["Desired state change"]
    deployment["Deployment definition"]
    orchestrator["Orchestrator apply"]
    revision["Environment revision"]

    subgraph artifacts["Environment artifacts"]
        resources["Resources"]
        services["Orchestration services"]
        replicaGroups["Replica groups"]
        replicas["Replicas"]
        routing["Routing bindings"]
    end

    desired --> deployment
    deployment --> orchestrator
    orchestrator --> resources
    orchestrator --> services
    orchestrator --> replicaGroups
    orchestrator --> replicas
    orchestrator --> routing

    resources --> revision
    services --> revision
    replicaGroups --> revision
    replicas --> revision
    routing --> revision
```

## Environment Revisions

An environment revision records the materialized runtime state produced by a
successful or failed deployment attempt. Revisions are scoped by source
resource and orchestrator service. The current revision model tracks:

- revision id
- deployment id
- source resource id
- service id
- revision number
- creation time
- revision status
- optional replica group
- optional base revision
- provider/orchestrator provisioning owner
- deployment definition snapshot

Environment revisions are internal runtime history. They support traceability
and rollback/reconciliation design, but they are not currently a user-authored
configuration revision surface.

## Replica Groups

Replica groups describe runtime instances for workloads that scale. They are
used by container app deployment and health/recovery flows to reason about
requested slots, occupied slots, runtime revision ids, and tear-down of retired
groups.

Replica groups are runtime artifacts. The stable user-facing resource remains
the container app or other workload resource that requested them.

Stop and background replica repair share a per-resource gate within the Control
Plane host. Stop waits for any ongoing repair, then suppresses new observations
and replacements until teardown and slot cleanup finish. The poller checks
lifecycle state under the same gate so it cannot act on a pre-stop snapshot.

## Resource Manager Responsibilities

Resource Manager owns the deployment coordination concerns:

- selecting the orchestrator
- applying the provider-described deployment
- recording applying, active, and failed deployment records
- creating environment revisions
- looking up previous replica groups
- invoking provider hooks after apply or failure
- coordinating post-apply tear-down and cleanup
- exposing deployment history through the Control Plane API/client

Providers own the resource-specific planning and projection concerns:

- determining whether accepted resource state implies deployment work
- describing service, workload version, routing, inputs, and replica groups
- projecting deployment status back onto stable resources when useful
- handling provider-specific applied/failure callbacks
- describing runtime resources that should be torn down after apply

## Non-Goals

Current orchestrator deployments are not:

- a public deployment template format
- a replacement for `ResourceTemplate`
- a Kubernetes, Docker Compose, or provider-native deployment object exposed as
  the CloudShell domain model
- a requirement that every resource become a scaled service
- a public rollout-history or traffic-splitting API

Those higher-level rollout and portability features remain proposal or future
direction work until the internal deployment/reconciliation boundary is stable.

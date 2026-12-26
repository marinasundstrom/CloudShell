---
title: Container apps
description: Run and operate containerized workloads through a stable CloudShell application resource.
---

# Container apps

Container apps give a containerized workload a stable application identity. You operate the app—its endpoints, health, dependencies, lifecycle, and telemetry—while its provider manages the lower-level runtime objects needed to run it.

> [!NOTE]
> Container apps and their authoring model are in preview. Provider behavior and configuration may change as CloudShell evolves.

## What you get

- **A durable application boundary.** The container app remains the resource you reference even when images, revisions, replica groups, or individual containers change.
- **Lifecycle and health.** Start and stop the workload, inspect readiness, and follow failures without switching away from Resource Manager.
- **Endpoints and routing.** See the application endpoint separately from replica-level addresses and runtime routing state.
- **Scaled runtime visibility.** Inspect the active revision, desired capacity, replica group, individual replicas, and the network relationships around them.
- **Correlated operations.** Move from resource state into logs, traces, metrics, activity, and related resources while preserving context.

<figure class="cs-doc-shot">
  <a href="../../images/resource-container-app-replicas.png"><img src="../../images/resource-container-app-replicas.png" alt="CloudShell environment map focused on a container app, its replica group, routing binding, and three running replicas"></a>
  <figcaption>The focused environment map connects the declared SignalR API to its active replica group, routing binding, and three runtime-managed containers.</figcaption>
</figure>

## Minimal resource template

```yaml
resources:
  - type: application.container-app
    name: api
    image: ghcr.io/example/api:dev
    replicas: 3
    endpoints:
      - name: http
        protocol: http
        targetPort: 8080
        port: 5080
        exposure: Local
```

The container app remains the stable resource. The selected provider resolves the image, placement, replica group, containers, and routing needed to realize it.

## Scale to zero and wake on demand

On a self-hosted Control Plane using local Docker, an idle app can run with zero replicas. The Control Plane listens for HTTP requests and polls RabbitMQ while the app sleeps.

1. Open the container app in Resource Manager and choose **Application → Scale and replicas**. If the app is running in fixed-replica mode, stop it first.
2. Under **Automatic scaling**, select **Scale with demand**. Set **Minimum replicas** to **0**, choose a maximum, and set **Scale down after (seconds)** to the time the app should stay warm after demand falls.
3. Enable one or both triggers from the table below.
4. Choose **Save scaling rules**, then **Start** the app once to arm the triggers. You can adjust the targets while the app runs.

| Trigger | What to configure | What wakes the first replica |
| --- | --- | --- |
| **Incoming HTTP requests** | Publish an HTTP endpoint and set **Concurrent requests per replica**. For external traffic, point the reverse proxy at the app's published loopback port on the Control Plane host. | The first request starts a replica. The listener holds that request until the worker is ready and returns HTTP 503 if activation takes more than 60 seconds. |
| **Messages waiting in a queue** | Choose the RabbitMQ resource under **Message source**, enter the queue name in the broker's configured virtual host, and set **Waiting messages per replica**. The broker's Management API must be reachable. | A single ready message starts a worker when the Control Plane observes it in the queue statistics. The app consumes the message as usual. |

For example, set a maximum of **4** replicas and a target of **10** waiting messages per replica. One message wakes one worker, 21 ready messages call for three, and 50 call for four. If both triggers are enabled, CloudShell uses the larger replica count requested by either trigger. Once the queue drains and requests finish, the app can return to zero after the configured delay.

An idle app stays armed across a Control Plane restart on the same host when you retain its data directory. An explicit **Stop** disarms it across restarts. Choose **Start** to arm it again. When upgrading from a version that kept activation state in memory, start each previously armed app once.

## Declared app and runtime resources

The container app is normally user-authored. Replica groups, replicas, routing bindings, and low-level containers are provider-created or runtime-managed resources. They remain available for diagnosis, but applications should depend on the container app rather than a particular replica.

This separation lets a provider replace a container, roll to a new revision, or reconcile scale without changing the resource identity used by the rest of the environment.

## When to choose a container app

Choose a container app when you want to validate the container boundary, run multiple replicas, or move a workload into a shared or self-hosted environment. For the shortest edit-and-run loop against trusted local source, a language-specific application resource such as a [.NET app](dotnet-apps.md) may be a better starting point.

Start with the [CLI guide](../get-started.md), then use the SignalR container app sample in the repository to explore replicas, routing, health, and telemetry together.

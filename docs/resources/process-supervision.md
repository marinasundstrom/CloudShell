# Process runtime supervision

CloudShell's built-in .NET, JavaScript, Python, Go and Java process controllers
share lifecycle supervision with the process-backed Configuration Store, Secrets
Vault, Device Registry and Event Broker services. These adapters support local
development, shared development hosts and production hosting under one owning
Control Plane process.

## Host policy

Configure the built-in adapters through dependency injection:

```csharp
services.Configure<ProcessRuntimeSupervisionOptions>(options =>
{
    options.MaxAutomaticRestarts = 3;
    options.RestartDelay = TimeSpan.FromSeconds(5);
    options.ShutdownGracePeriod = TimeSpan.FromSeconds(10);
});
```

Defaults are no automatic restarts, a two-second retry delay and five seconds of
graceful shutdown. The restart limit is 0–100; delay is bounded to one hour and
grace to five minutes. Options are captured when the runtime supervisor is first
used. Generic executable resources use `ExecutableProcessRuntimeOptions`, with
the same defaults and bounds; see [Executable applications](executable-applications.md).

Commands serialize per resource. Starting an already running resource is
idempotent. Restart completes termination before starting a replacement. A stop
clears delayed recovery before termination, and accepted cleanup finishes even
when the request is subsequently cancelled. Unix processes receive SIGTERM;
Windows processes receive a window-close request where supported. After the
grace period the runtime kills the process tree and waits up to ten seconds for
exit. Failed termination retains ownership rather than permitting replacement.

Nonzero exits are observed without a UI or monitoring request. They become
Failed, or Starting while waiting for an allowed retry. Zero exits become
Stopped. The retry budget counts across successive crashes, including briefly
successful launches; only an explicit Start or Restart resets it. Failed startup
validation or readiness ends recovery. Backing-service readiness timeout and
startup cancellation clean up the owned process. Java and .NET build cancellation
also terminates the owned build process.

Host shutdown cancels outstanding startup/recovery and stops owned workloads.
Controller disposal is idempotent and subsequent starts are rejected. Language
output remains in its existing bounded runtime buffer; restarting retains the
existing behavior of clearing that buffer. Recovery does not provide durable log
storage.

## Local-container replica and proxy runtime

`AddLocalContainerApplicationProcessRuntime` uses the same
`ProcessRuntimeSupervisionOptions` policy, captured when its bridge is constructed.
It supports both Development and Production host environments. This adapter runs
mapped local projects as OS processes; the container-app resource shape does not
turn those processes into isolated containers.

Each application owns one recovery unit: its replica set and ingress proxy.
Commands serialize per application, so a slow start does not lock unrelated
applications. Start is idempotent while the unit is running; Restart holds the
same lock through cleanup and replacement. All replicas must pass readiness and
the proxy must bind successfully before Running is reported. The configured
`ReplicaStartTimeout` (positive, at most one hour) bounds the entire startup,
including slow health responses and proxy binding. Cancellation, readiness failure
or proxy-bind failure cleans up partial startup. The completed start request's
cancellation token is not retained as the proxy lifetime token.

Any unexpected replica exit (including exit code zero) or proxy shutdown fails
the service unit. The supervisor stops its remaining members before a delayed
whole-unit retry. This deliberately interrupts existing HTTP/WebSocket sessions;
it is not a rolling repair or zero-downtime replacement. Retry counts do not reset
when a replacement briefly runs. Explicit Start/Restart resets the budget; Stop
cancels a pending retry. Failed startup/readiness or failed cleanup ends automatic
recovery rather than looping. Failed cleanup retains ownership for explicit retry.

Shutdown stops the proxy with a ten-second cancellation budget and bounded wait,
then terminates replicas in parallel with the shared graceful/forced-stop policy.
One replica cleanup failure does not skip the others. Host shutdown cancels ongoing
startup and recovery, awaits observers, then cleans every unit. Disposal is
idempotent and subsequent starts are rejected. Published replica lists use stable
snapshots; a proxy with no ready unit responds with 503. Existing state projections
now report Starting, Stopping and Failed (Resource Manager Degraded) instead of
collapsing failures into Unknown.

The existing handler, provider operations, authoring mappings, API/client dispatch,
resource identity, replica endpoints, log and monitoring contracts remain in place.
Custom runtime handlers continue to own their own supervision. No template or
transport-specific recovery policy is introduced. Process ownership and retry
budgets remain in memory; these changes do not add detached adoption or durable
host-restart reconciliation.

Live integration checks use real local HTTP replica processes and cover both host
environments, concurrent starts, restart replacement, request-token independence,
crash budget exhaustion/reset, proxy shutdown, delayed recovery cancellation,
readiness timeout/cancellation, bind failure and shutdown cleanup. These fixtures
currently run on POSIX with Python 3; Windows process-tree behavior still needs a
native integration fixture.

## Integration parity

Provider runtime controller contracts remain the ownership boundary. Existing
Start, Stop and Restart operations and API/client dispatch are unchanged. State
providers project Starting/Stopping and Failed as the existing Resource Manager
Starting/Stopping/Degraded states, so shell surfaces need no runtime-specific
state model. Custom controller implementations own their own supervision; these
host options and shutdown hooks apply to built-in process controllers only.

The policy is host configuration, not a new resource attribute or template field.
Launchers can configure it through DI. Language SDKs and remote clients continue
to invoke the existing domain lifecycle operations. Environment resolution,
artifact preparation and provider-specific command factories stay with their
providers. Startup diagnostics do not include raw process launch exceptions.

## Limits and remaining work

Ownership and retry budgets are in memory. Restarting the Control Plane does not
adopt detached processes or restore retry counters. This is not an OS service
manager or a security sandbox: daemonized or reparented children can escape
process-tree termination, especially if their parent exits during graceful
shutdown. Deploy workloads under an appropriate OS service/container boundary
when stronger containment is required.

Docker runtime policy remains owned by the container host. Persistent reconciliation, durable output, bounded build
execution independent of caller cancellation, and health-triggered recovery are
separate remaining work. Automatic recovery here responds to process exit, not
application health or readiness degradation after successful startup.

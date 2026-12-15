# Executable Applications

`application.executable` runs a host-readable command through the provider-owned
`ExecutableApplicationProcessRuntimeController`. The built-in type supports
Start, Stop and Restart, process metrics, observed lifecycle state and optional
local filesystem volume attachments. It serves launcher-created development
hosts, shared development hosts and production hosts running trusted processes.
The WebUI invokes Control Plane operations; it never owns the process.

## Authoring and runtime registration

`ResourceGraphBuilder.AddExecutableApplication` supports command, arguments,
working directory and volume declarations, for example:

```csharp
graph.AddExecutableApplication("worker")
    .WithCommand("/opt/worker/worker", "--port 5127", "/srv/worker");
```

`AddExecutableApplicationResourceType()` registers the process controller,
execution handlers and a host shutdown service. Graph integration projects
observed state and metrics into Resource Manager. Explicit executable paths and
working directories must be accessible to the execution identity. Plain command
names are resolved through the host's PATH. No shell is inserted implicitly.

The runtime exports `CLOUDSHELL_RESOURCE_ID` and `CLOUDSHELL_RESOURCE_NAME` to the
child. Resource-specific endpoint/environment-variable injection and service
discovery are not implemented by this generic runtime. Do not infer those
capabilities from other application providers.

## Lifecycle and supervision

Lifecycle operations are serialized per resource. Repeated Start while running
is idempotent. Restart stops the old process before starting the supplied resource
snapshot; a failed replacement is reported as failed, without claiming rollback
to the old process. Different resources can be operated independently.

The supervisor observes exits without requiring UI or metric polling. Zero exit
codes become Stopped; nonzero exit codes become Failed, projected as Degraded in
Resource Manager. Its snapshot records the last exit code, current PID, automatic
restart count and update time. Monitoring summaries retain exit/restart information
when the process no longer supplies live metrics. Running means the process was
launched and is alive, not that application-level readiness has been established.

Automatic crash recovery is a host policy and is disabled by default:

```csharp
services.Configure<ExecutableProcessRuntimeOptions>(options =>
{
    options.MaxAutomaticRestarts = 3;
    options.RestartDelay = TimeSpan.FromSeconds(2);
    options.ShutdownGracePeriod = TimeSpan.FromSeconds(5);
});
```

Only nonzero exits trigger automatic recovery. The retry budget is consumed across
the entire run, not reset by brief successful launches. Exhaustion leaves a failed
resource for operator intervention. A failure to launch a retry ends recovery.
Manual Start or Restart begins a fresh budget. Retries reuse the accepted runtime
resource snapshot; applying new command settings requires a manual restart.

Stop cancels pending recovery. It sends SIGTERM on Unix or requests window closure
on Windows, waits up to the configured grace period, then forces termination of
the process tree if the parent is still alive. It waits for parent exit before
releasing attachment links. Cancellation before accepting the action changes
nothing; once Stop owns cleanup, caller cancellation does not abandon the process.
Restart cancellation after stopping leaves the workload stopped.

A hosted shutdown hook stops owned workloads concurrently before service disposal,
awaits supervision shutdown and prevents later starts. Disposal is idempotent.
The runtime does not adopt arbitrary PIDs or persist process handles. All process
ownership is Control Plane-scoped by default. An absolute `OwnershipDirectory`
in `ExecutableProcessRuntimeOptions` enables verified same-machine adoption after
a controller crash; see [durable reconciliation](process-supervision.md#durable-same-machine-reconciliation).
Normal shutdown still stops workloads. Durable mode currently rejects resources
with local-process volume attachments, pending attachment lease recovery.

## Storage, diagnostics and production boundaries

[Local-process attachments](storage-and-volumes.md#local-process-attachments) are
opt-in writable filesystem links. Links are released on observed process exit,
failed launch, Stop, Restart and host shutdown; backing data is retained. Automatic
recovery reacquires attachments. Read-only mounts require an enforcing adapter.

Expected startup/lifecycle failures return non-secret diagnostics. Stdout/stderr
are drained so output cannot block the process, but this adapter does not yet
publish them to the Logs API. Persistent log capture remains work to do.

Production hosts must choose execution identities, OS permissions, resource
limits, host service supervision and backups. Graceful shutdown assumes a
foreground workload that manages its children. Daemonized or reparented children
can escape parent-tree termination; OS service managers, job objects or container
isolation are needed for strict containment. Host crashes require the opt-in ownership journal for safe
survivor adoption. Windows console programs may require force termination if
they have no window-close handler. These constraints also matter in shared
multi-user development environments.

## Provider and API parity

Start-only custom controllers continue to implement
`IExecutableApplicationRuntimeController`. Implement
`IExecutableApplicationLifecycleController` to expose Stop/Restart and snapshots;
otherwise those operations report unavailable. Custom controllers own their host
shutdown integration. `IExecutableApplicationRuntimeMonitor` supplies metrics.

The provider dispatches `executableApplication.start`, `.stop` and `.restart`
instructions with the process capability and existing resource snapshots. UI and
remote API clients use ordinary resource lifecycle actions and existing
permissions, including referenced-volume mount permissions. No parallel UI model
or transport endpoint is introduced. Runtime observations/retry counters are not
serialized into templates or persisted desired state.

Other language-specific process runtimes retain their own lifecycle implementations;
this supervisor does not silently replace them. Remaining parity work includes
durable output and stronger containment across those runtimes. Real-process tests
cover concurrent starts, restart replacement, graceful
and forced shutdown, exits, bounded retries, cancellation and host shutdown.

Other language and backing-service adapters use the shared
[process supervision contract](process-supervision.md).

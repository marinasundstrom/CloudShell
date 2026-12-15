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
budgets are in memory by default. The opt-in ownership journal below enables
verified adoption after a controller crash.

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

## Durable same-machine reconciliation

Both `ProcessRuntimeSupervisionOptions` and `ExecutableProcessRuntimeOptions`
accept an optional absolute `OwnershipDirectory`. Configure the same private,
persistent **local** directory for every built-in process controller in a host,
and reuse it in replacement hosts. Enable it before launching workloads:

```csharp
services.Configure<ProcessRuntimeSupervisionOptions>(options =>
    options.OwnershipDirectory = Path.Combine(runtimeDataDirectory, "process-ownership"));
services.Configure<ExecutableProcessRuntimeOptions>(options =>
    options.OwnershipDirectory = Path.Combine(runtimeDataDirectory, "process-ownership"));
```

This policy applies equally to developer launcher hosts, shared development and
production hosts. An unset directory preserves the previous in-memory behavior.
Existing unjournaled workloads cannot be discovered safely: stop and account for
those workloads before enabling it. Losing or changing the directory loses the
ownership evidence; it must not be used to bypass a blocked launch.

Each resource holds an exclusive file lock for its controller lifetime. The
versioned JSON journal records the resource ID, runtime kind, machine name,
launch phase, process IDs and exact process start timestamps, and consumed retry
budget. Replica units also record their replica count and port layout. Commands,
arguments, environment values and credentials are never written. New Unix files
use owner-only permissions; administrators must secure existing directories and
Windows ACLs. Journal updates flush a temporary file before atomic replacement.
This is local process fencing, not distributed fencing or a power-loss transaction
across filesystem and OS process creation.

The runtime writes Pending before launch and Running only after recording the
process identity (and, for replica units, completing readiness and proxy binding).
On an existing Start/Stop/Restart request, a replacement controller acquires the
lock and verifies every recorded PID against its start timestamp. Start adopts a
verified survivor instead of launching another one. Replica adoption checks the
saved port/count layout, verifies readiness and reconstructs the in-host proxy;
it does not launch a second replica set. Stop and Restart operate on the verified
survivors with the normal bounded cleanup policy. Retry counts survive adoption;
idempotent Start does not reset them. An adopted process exit is treated as a
failure because the new controller cannot reliably retrieve its original exit
code.

A competing controller, corrupt record, interrupted Pending launch, changed
process identity, wrong machine/runtime kind, or missing recorded process blocks
launch. Absence of the parent PID is not proof that its children have stopped.
Unverified processes are never terminated as part of reconciliation. A verified
replica unit that fails readiness/proxy reconstruction is cleaned up and reported
Failed rather than duplicated. Diagnostics are sanitized through existing domain
operations; API/client and UI contracts are unchanged.

Reconciliation is operation-driven, not automatic inventory replay at boot.
Launchers must re-declare the same stable resource IDs and matching runtime
definitions and issue Start; persisted registrations alone do not start workloads.
Adoption preserves the running configuration. Changes to commands, environment or
service endpoints require explicit Restart; the journal is not a desired-state
configuration drift detector. Normal host shutdown still stops
owned processes. A crashed controller may leave survivors for a replacement to
adopt; this does not add a detach-on-shutdown mode. A full machine reboot usually
leaves absent PIDs and therefore requires operator reconciliation. There is no
force-adopt/repair API yet: stop controllers, verify and terminate any remaining
workload descendants, and only then administratively repair the affected journal.
Never delete lock files while a controller might still hold them.

The original redirected output pipes cannot be reattached. Surviving workloads
must tolerate their launcher disappearing; stdout/stderr history is not recovered.
Generic executable resources with local-process volume attachments are rejected
in durable mode until attachment lease recovery is implemented. Custom runtime
providers must implement equivalent fencing and identity verification themselves;
this journal does not manage Docker or remote execution hosts.

Real-process tests kill a separate controller without killing its child, verify
exclusive ownership, adoption without duplicate launch, restart replacement and
shutdown cleanup in Development and Production settings. Additional checks cover
ambiguous/corrupt/missing identities, retained retry budgets and live replica
adoption with a rebuilt HTTP proxy. These fixtures currently run on POSIX; native
Windows crash/adoption verification remains required.

## Limits and remaining work

This is not an OS service manager or a security sandbox: daemonized or reparented
children can escape process-tree termination, especially if their parent exits
during graceful shutdown. Use foreground workloads that manage their children;
stronger guarantees need OS job/process-group or container boundaries. Journal
identity checks do not replace those boundaries. Shared-network-filesystem locks
and multi-machine takeover are unsupported.

Docker runtime policy remains owned by the container host. Automatic boot replay,
operator repair tooling, durable output, attachment recovery, bounded build
execution independent of caller cancellation, and health-triggered recovery are
separate remaining work. Automatic recovery here responds to process exit, not
application health or readiness degradation after successful startup.

## Automatic startup recovery

Hosts may opt into `ResourceStartupRecoveryOptions.Enabled`. Accepted Start and
Restart operations persist running intent; Stop persists stopped intent, before
runtime execution. Only persisted registrations receive intent. Existing rows
have no inferred intent, and normal host shutdown does not erase it.

After migrations, persisted declarations and host-scoped cleanup, startup replays
captured intent with a bounded per-operation timeout (two minutes by default).
Stopped intent takes precedence over declaration auto-start. Dependencies with
explicit stopped intent block dependent startup, while independent resources can
continue. Missing providers, unsafe runtimes and timeouts produce sanitized
startup diagnostics. This is one startup pass, not an ongoing reconciliation loop.

`IResourceStartupRecoveryPolicy` is a provider opt-in promise of ownership-fenced,
idempotent lifecycle replay. Built-in policies require the concrete durable
process runtime and an absolute ownership directory; mapped local-process
replica/proxy units participate. Container-host runtimes and custom controllers
are not implicitly safe. The startup path reuses ordinary lifecycle dispatch;
only its internal recovery context bypasses stale observed-state availability
checks. Per-resource serialization guards intent recording and execution.

Development and Production use the same policy. Choose a persistent private
ownership directory and persistent Control Plane database for standing hosts.
The underlying journal's same-machine, foreground-process and mount limitations
still apply. Boot recovery does not introduce distributed leases or automatic
container adoption.

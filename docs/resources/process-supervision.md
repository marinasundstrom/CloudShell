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

The local-container application replica/proxy bridge is a separate runtime and
still needs recovery and shutdown parity. Docker runtime policy remains owned by
the container host. Persistent reconciliation, durable output, bounded build
execution independent of caller cancellation, and health-triggered recovery are
separate remaining work. Automatic recovery here responds to process exit, not
application health or readiness degradation after successful startup.

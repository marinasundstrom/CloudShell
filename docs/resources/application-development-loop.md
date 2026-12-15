# Application development loop

CloudShell offers contextual shortcuts on application resources so development
work can begin from the application already being inspected.

## Buttons and behavior

| Action | Where | Behavior |
| --- | --- | --- |
| Configure dev tunnel | Application **Endpoints** view, beside each unconfigured HTTP(S) endpoint | Opens tunnel creation with the application and endpoint selected. Choose URL lifetime and access, then create. CloudShell creates the provider and network; starting after creation is selected for this shortcut. |
| Rebuild | Application resource action menu | Builds configured source without stopping or starting its application process. |
| Rebuild and restart | Application resource action menu | Confirms disruption, stops the application, builds, then starts only if the build succeeds. It follows normal restart availability rules; use Rebuild then Start for a stopped application. |

Tunnel shortcuts inspect visible saved mapping definitions, not only live tunnel
URLs. A configured tunnel remains configured while stopped. Another endpoint on
the same application can still have its own shortcut. The form returns to the
application after completion; users do not need to find a network resource to
complete setup. If activation fails after saving, retry activates the saved
configuration without creating duplicate resources. See
[Development tunnels](development-tunnels.md) for URL/access choices and prerequisites.

A failed **Rebuild** leaves the existing process alone. A failed **Rebuild and
restart** leaves the process stopped/failed and reports the failure; it does not
start stale output. Inspect the resource's build log before retrying. Cancellation
terminates the build process. Operations share the resource's process-supervision
lock with start/stop/restart. Automatic process recovery after a successful rebuild
relaunches the process without rerunning the explicit build step.

## Supported source configurations

| Resource | Build configuration |
| --- | --- |
| .NET app | Local project path; `dotnet build`. Prebuilt executables and uploaded artifacts are not rebuildable. |
| Java app | Existing configured Maven/Gradle build tool and arguments. |
| Go app | Local source/package; `go build`. Prebuilt binary resources are not rebuildable. |
| JavaScript app | Explicit `development.buildScript`, e.g. `build`, using its configured package manager. |
| Python app | Explicit `development.buildModule`, e.g. `build`, using its configured Python command. |

C# builders provide `WithBuildScript("build")` for JavaScript and
`WithBuildModule("build")` for Python. Templates can author the same attributes;
dedicated fluent helpers for these two settings in other launcher languages remain
follow-up work. These settings are independent of the application's run script/module. Build tools and
dependencies must already be installed on the execution host. Missing source/build
configuration or an unsupported runtime makes the action unavailable, with a reason.
Generic executable resources and image-only containers do not gain a pretend build
operation; a provider needs source-build support before offering these actions.
Container source-image adapters also need a dedicated integration with the build
action contract; this slice covers the five host-run application providers.

Development servers and file watchers may independently react to changed build
output. Rebuild means CloudShell does not issue a process restart; it does not
suppress the application's own watch/hot-reload behavior.

## Domain and extension contract

`rebuild` and `rebuild-and-restart` are domain operations, projected through the
existing Resource Manager action/API/client path. Both require the lifecycle
operation permission. Rebuild-and-restart has restart semantics, including dependency checks, volume
authorization, lifecycle state rules, and the restart confirmation presentation.
The UI invokes managers, never local build commands. Provider execution dispatches
resource snapshots to the configured `IApplicationDevelopmentRuntime`; the execution
handler rechecks build support. Runtime controllers own execution, output, process
serialization, cancellation, and shutdown. Providers must retain failure semantics
and capability checks when implementing equivalent commands.

Configure-dev-tunnel is an authoring shortcut rather than a process lifecycle
operation. It navigates to the existing template creation flow with target context;
creation and optional activation retain their normal manager permissions. Desired
build settings and tunnel mappings persist as resource definitions. Build processes
and observed tunnel URLs remain runtime state.

## Follow-up guides

Write a worked local-development guide demonstrating:

1. Start an application and inspect its endpoint and logs.
2. Edit source and compare Rebuild with Rebuild and restart.
3. Introduce a build failure, inspect output, and recover.
4. Configure a restricted temporary tunnel directly from the application.
5. Reuse an existing reserved URL, then demonstrate explicit public access.
6. Stop the host and explain session cleanup and retained reservations.

Include screenshots of the contextual actions and a live authenticated-browser
verification. This specification documents current buttons and contracts; the
step-by-step guide remains follow-up work.

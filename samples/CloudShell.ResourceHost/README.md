# CloudShell Resource Host Sample

This sample hosts CloudShell UI and the Control Plane in the same ASP.NET Core
process. It adds a custom resource extension and declares three sample resources
at startup.

## Run

From the repository root:

```bash
dotnet run --project samples/CloudShell.ResourceHost --urls http://localhost:5102
```

Open:

```text
http://localhost:5102
```

The sample configuration enables the built-in Identity mode so the in-memory
`alice` user and programmatic resource grant are exercised by default. Open the
sign-in page and use:

```text
Email: alice@example.test
Password: CloudShell123!
```

Useful routes:

```text
http://localhost:5102/resources
http://localhost:5102/api/control-plane/v1/resources
http://localhost:5102/openapi/control-plane-v1.json
```

Browser requests after sign-in use the CloudShell authentication cookie. For a
fully permissive local-development run, disable authentication explicitly:

```bash
dotnet run --project samples/CloudShell.ResourceHost -- --urls http://localhost:5102 --Authentication:Enabled=false
```

In permissive mode, the Control Plane API is unauthenticated and authorization
allows all operations, so command-line inspection works without a cookie:

```bash
curl http://localhost:5102/api/control-plane/v1/resources
```

## Access Model

Alice has the `CloudShell.Reader` role plus programmatic grants for
`resources.read` on `sample:api` and `resources.manage` on `sample:database`.
The reader role grants shell, resource read, and observability read
permissions, but no wildcard resource scope. The programmatic grants make the
guarded Resource Manager view intentionally scoped to API inspection and
database management; `sample:worker` remains hidden from Alice. Activity
created from Alice's browser/API session is audited with the signed-in account
identifier, `alice@example.test`; the programmatic grant principal key remains
`alice`.
Username sign-in is disabled by default, so `alice` is not accepted as a login
identifier unless `Authentication:BuiltInIdentity:AllowUserNameSignIn=true` is
configured.

Use this sample for both cases:

- Default run: authentication is enabled and the UI/API enforce Alice's
  permissions and resource grants.
- Permissive run: pass `--Authentication:Enabled=false` when you want the
  early local-development behavior where every resource and operation is
  visible.

## What To Look For

- The project references `CloudShell.Hosting`, the reusable Razor class library
  that carries CloudShell shell components and static assets.
- `Program.cs` registers the Control Plane with
  `builder.AddCloudShellControlPlane()` and adds CloudShell UI separately with
  `builder.AddCloudShellUi(...)`.
- `SampleResourceControlPlaneExtension` contributes the sample resource
  provider to the Control Plane.
- `SampleResourceManagerUiExtension` contributes the Resource Manager
  registration UI metadata for the sample resource type.
- `Pages/RegisterSampleResource.razor` is a normal Razor component used by the
  sample resource type registration flow.
- `SampleResourceProvider` exposes sample API, database, and worker resources.
- Sample resources advertise provider-backed lifecycle actions through the
  `resourceActions` API dictionary.
- The startup `DefineResources(...)` block uses manual `.Declare(...)`
  provider-backed declarations for `sample:api`, `sample:database`, and
  `sample:worker`, so they are visible immediately in permissive Resource
  Manager and Control Plane API runs. Authenticated users still see only the
  resources allowed by their grants and scoped role permissions.
- `Program.cs` calls `ConfigureInMemoryIdentity(...)` to register the built-in
  provider with an in-memory ASP.NET Core Identity store and an `alice` test
  user. Alice can sign in with the configured password, is exposed as a user
  principal, and receives `resources.manage` on `sample:database` through the
  programmatic grant model.
- In-memory identity users, roles, claims, and grant-derived resource
  permissions are local-development test state. They are not persisted and are
  cleared when the sample process stops.

Runtime state is stored under `samples/CloudShell.ResourceHost/Data/` and is
ignored by git.

## Operations workspace

Open **Resources → Sample API**. The [Sample service widget](Pages/SampleOperationsSummary.razor)
shows endpoint and dependency counts. Select **Service details** to inspect
the simulated lifecycle, version, region and dependency states. Follow
**Sample Database** to its dashboard and open its details to see the case
with no dependencies.

[SampleResourceExtension](SampleResourceExtension.cs) registers the widget
and [details pane](Pages/SampleServiceDetails.razor) in separate CoreShell
outlets. The widget passes the registered pane ID to
`OperationsNavigation.CustomPane` so its link matches the tab. Both views
use the shell's workspace context and shared components without custom CSS.
Edit dashboard changes the selected resource's layout. Users with
`shell.configure` can also save organization defaults.
See [Operations workspace](../../docs/operations-workspace.md).

### Design preview inventory

The opt-in preview also adds six simulated health checks to Sample API, Sample
Database, and Sample Worker. A deterministic evaluator returns unhealthy,
healthy, and unknown observations without network requests, for reviewing both
the environment health overview and resource health details.

Set `DesignPreview__Enabled=true` when running this sample to include simulated
SQL-server/database, broker/queue, container-app/replica, and Device Registry resources alongside the three services.
The fixture includes two Resource Groups, a three-level parent/child hierarchy,
long labels, and running/stopped/degraded/unknown states. SQL Server and RabbitMQ
use the real built-in UI contributions. SQL Server has seven database resources;
RabbitMQ has six deterministic queue-counter entries, thirty throughput samples,
and matching topology with four exchanges and six bindings, including long routing keys.
The extra SQL/RabbitMQ provider UI and the simulated dashboard provider are enabled
only for this opt-in preview. Resources are labeled simulated.
The Device Registry includes four in-memory devices with mixed presence, long names,
and populated desired/reported twins. Preview device changes reset when the host restarts;
no real device identity or service is contacted. Open `/resources/sample%3Adevices`
and choose Devices to inspect them. Device detail panels use the shared bounded
panel and property-row patterns; populated details and twins were checked at
420px in both themes and at 2560px in light mode.

The container app at `/resources/sample%3Acontainer-app` includes three linked replicas,
a long image reference, revision identifier, container names, and a shared host label.
The app also depends on a simulated archive volume for checking linked storage
rows when mount targets and usage are unavailable. RabbitMQ exposes three safe
environment values, including a long path, in its Configuration → Environment view.
These fixtures never mount a host path or resolve external services.
Monitoring supplies two deterministic snapshots and one unavailable reading;
its preview provider handles only these replicas, ahead of real runtime monitors.
Monitoring was reviewed at 420px, 1280px, and 2560px across light/dark themes,
including table scrolling on mobile and the running count after stopping a simulated replica.
These are in-memory layout fixtures; they do not start containers or validate runtime
reconciliation, deployment, or monitoring telemetry. Deployment, Revisions, and
Scale and replicas were reviewed across 420px, 1280px, and 2560px layouts in light
and dark themes.

Open `/resources/sample%3Asql` and `/resources/sample%3Abroker` to review populated
widgets, then follow View databases / Broker details to their operations panes.
Use the theme menu to compare Light and Dark, and Edit dashboard to rearrange cards.
 It starts no SQL or broker processes
and does not validate live provider telemetry. Use it to review hierarchy,
Resource Group sections, filtering, compact/full inventory, and both themes.

Verified populated widgets at 1280px and 420px widths in Light and Dark: seven SQL
registrations (including degraded/unknown states and a long name), six broker
queue counters, widget-to-pane navigation, single pane headings and preserved
configuration groups. These checks exercise UI composition with simulated data,
not connectivity to SQL Server or the RabbitMQ Management API. Individual queue
resource widgets remain future work.

### Lifecycle UX preview

Set `--DesignPreview:StartupDelayMilliseconds=60000` to keep Start/Restart in
`Starting` for a minute. While starting, the sample provider advertises **Abort
startup** using the Stop lifecycle action. Aborting cancels the pending start,
leaves the resource stopped, and permits a new start. This is simulated provider
behavior; it launches no external process. The default remains immediate startup.
Use it to review transition indicators and available commands in expanded and
compact resource lists in both themes.

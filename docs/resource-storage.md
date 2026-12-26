# Tenant and environment storage

CloudShell assigns storage on the destination host. A deployment describes
resources and permissions. The administrator chooses where CloudShell can
write. A resource name, shell origin, display name or uploaded filename
cannot select a tenant, a disk or a network share.

## Host configuration

One Control Plane serves one environment. Storage allocation is automatic
when the host configures any of the following.

- With `CloudShell:EnvironmentAccess`, the authenticated destination's
  tenant ID and environment ID determine the partition.
- Without tenancy, set `CloudShell:EnvironmentId` for an environment-only
  partition. Setting storage roots alone uses the .NET host environment name.
- Hosts without these settings retain existing paths for compatibility.

For example, use the following on an environment-only server. A tenant host
keeps its existing [environment membership](authentication-and-authorization.md)
configuration in place of the top-level environment ID.

```json
{
  "CloudShell": {
    "EnvironmentId": "test",
    "ResourceStorage": {
      "Root": "/srv/cloudshell/state",
      "FilesRoot": "/mnt/team-files"
    }
  }
}
```

`Root` defaults to `CloudShell:DataDirectory`, then the host content root.
`FilesRoot` defaults to the same location and can be an administrator-mounted
filesystem. Use a private, persistent local disk for state. SQLite uses
[write-ahead logging](https://sqlite.org/wal.html) for the blob index and requires
local filesystem semantics. CloudShell does not mount shares or distribute
mount credentials. Keep roots outside public directories.

The host captures the allocation at startup. Changing IDs or roots requires
a restart. Each partition has separate state, file and user directories.
Tenant IDs are case sensitive. Environment IDs follow the case-insensitive
admission policy. IDs become stable digests. A tenantless environment has
a separate namespace even if its ID matches a tenant environment.

For backup and diagnosis, the current layout below either root starts with
`tenant-<tenant digest>/env-<environment digest>` or
`environments/env-<environment digest>`. Digests are lowercase SHA-256 hex
of UTF-8 IDs, with the environment uppercased invariantly. Within that
partition the allocator chooses the area, purpose and resource or user key.
Providers must use the allocation API so this layout can evolve.

## Private mounts

Assign a different service identity to each environment. On a shared export,
have the administrator own the root and tenant parents, pre-create the environment
directories and grant each identity access only to its own directory. On Unix
use mode 0700. The allocator refuses group or other permissions on existing
environment directories and their allocated descendants, including lookups.
Review existing permissions before upgrading. Windows requires administrator
ACLs. On SMB enforce access on the server even when client mount options
present private modes locally. Never give workloads the host mount credentials.

For mounted storage set `CloudShell:ResourceStorage:FilesRootId` to an ID
such as `team-files`. Put that exact text with an optional newline in a
read-only `.cloudshell-root-id` at the explicit `FilesRoot`. Keep the underlying
unmounted directory empty. A missing, redirected or mismatched marker blocks
startup and further file allocations. Managed blob requests recheck storage
after authorization and return 503 when unavailable. The marker detects
mount mistakes. It provides no authentication. Checks do not revoke open
handles or protect cached paths between allocations.

## Creation events

Use [local host commands](hosting-model.md#local-tenant-and-environment-creation)
to register a tenant before its first environment or let host startup
register the assignment automatically.

A host administrator can opt in to durable registration with one or both
scripts under `CloudShell:Lifecycle`. For example, use the following alongside
the tenant's existing environment access and storage configuration.

```json
{
  "CloudShell": {
    "Lifecycle": {
      "TenantCreatedScript": "/opt/cloudshell/admin/create-share",
      "EnvironmentCreatedScript": "/opt/cloudshell/admin/grant-directory",
      "TimeoutSeconds": 60
    }
  }
}
```

The Control Plane registers the configured assignment before every-start
preparation and mount verification. First registration emits `TenantCreated`,
then `EnvironmentCreated`. A second environment in the same tenant emits
only `EnvironmentCreated`. For tenantless hosts configure only the environment
script. Changing membership, restarting or changing a script path never
replays a completed creation. Enabling this on an existing installation
treats the first registration as creation. Review existing shares first.

Creation scripts follow the [administrator preparation](#administrator-preparation)
execution contract. They also receive `CLOUDSHELL_EVENT` and a stable
`CLOUDSHELL_EVENT_ID` (32 hex characters). Use the latter as an idempotency
key with the external provisioner. A tenant script has no environment ID.
For example, create the share once in the tenant handler and grant the
environment's service account access in the environment handler. Keep
mount checks that must run on every boot in startup preparation.

By default, registration persists in a private local `lifecycle/assignments.db` under the
tenant partition or the tenantless environment partition on the state root.
Back up this SQLite database with the local state. Hosts sharing a tenant
must use the same registry and consistent script settings. An independent
state root has its own lifecycle unless [shared coordination](#shared-coordination)
is enabled. Never share SQLite over SMB.

The registry commits the event ID before delivery and serializes handlers
within a tenant. A failed script stops registration and leaves its event
pending for the next attempt. Restore a missing handler to retry. A crash
after external work but before completion can repeat delivery with the same
ID. Completed events stay completed even if a later mount check fails.
An event without a configured handler is recorded as complete. Removing
an assignment from configuration retains its registration and data.
Only the host can register assignments. An admitted Control Plane administrator
can [review and retry](control-plane-api.md#lifecycle-administration) an existing
incomplete event. A retry uses the original event ID and pinned host settings.
It cannot create missing records or rerun successful or recurring scripts.

## Shared coordination

For separate Control Plane hosts, provision a dedicated SQL Server database
per installation. Run [lifecycle.sql](../eng/sql/lifecycle.sql) as its
administrator on both new and existing databases before upgrading any host.
Grant each trusted host principal SELECT, INSERT and UPDATE on both
`dbo.CloudShellLifecycleAssignments` and `dbo.CloudShellPreparationAttempts`,
plus access to SQL Server application locks. Use a protected host configuration source for the connection string.
Configure the following alongside the [creation scripts](#creation-events)
on **all** hosts, including administrative commands.

| Host setting | Value |
| --- | --- |
| `CloudShell:Lifecycle:Coordination:Provider` | `SqlServer` |
| `CloudShell:Lifecycle:Coordination:ConnectionString` | SQL Server connection string specifying server and database |

Use a trusted server certificate. Keep credentials out of templates, scripts
and command arguments. This database holds assignment digests, event kinds,
handler presence, attempt outcomes, exit codes, IDs and timestamps. Membership, provider files and normal
Control Plane persistence stay separate. Protect the database as administrative
state. Only participating hosts should be able to change completion records.

The first host to obtain the [session lock](https://learn.microsoft.com/en-us/sql/relational-databases/system-stored-procedures/sp-getapplock-transact-sql)
for a tenant registers it before its environment. Tenantless environments
lock independently. The host holds the lock during delivery and checks
ownership before marking completion. A waiting host has twice the longer configured
script timeout plus ten seconds to acquire the lock. A missing schema,
invalid coordinator, lost session or timeout fails registration without
falling back to SQLite. Handler presence must match the initial registration.
Changing an executable path does not replay a completed event.

A failed host can leave external work running after the lock is released.
Deduplicate by event ID at the provisioner, including overlapping retries.
Each host still runs its own every-start preparation. A creation handler
must prepare shared infrastructure accessible from whichever host wins.

To switch registries, stop all registering hosts, finish pending work,
back up existing journals and reconcile provisioned resources first.
Local records are never automatically merged. An empty shared registry
generates new events and IDs. Ensure handlers can safely adopt existing
resources. Switch all hosts together to avoid independent deliveries.

### Verify shared coordination

After restoring the solution, run
`bash eng/containers/verify-lifecycle-coordination.sh` with Docker,
OpenSSL and support for Linux amd64 containers. This starts a disposable
SQL Server 2022 Developer container with `ACCEPT_EULA=Y` on a random
loopback port. Run it where the SQL Server Developer terms are accepted.
It uses generated credentials and a separate, restricted database login
for the combined host processes.

Four processes register assignments using distinct local roots. The fixture
checks tenant ordering, case-insensitive environment deduplication and
retry on a different host. It then disconnects the test login during
delivery, checks recovery with the original ID, omits a required handler
and takes the coordinator offline. Expected registration failures appear
during those checks. The command exits zero only after verifying that no
local journal was created. It removes the container and temporary files.

## Preparation history

The journal records a start before invoking a configured script. Each attempt
gets a fresh `CLOUDSHELL_ATTEMPT_ID`. Use it to find the corresponding
provisioner logs. Continue to deduplicate external creation work by
`CLOUDSHELL_EVENT_ID`, which stays stable across retries.

Manual retries record the initiating principal's [access audit fingerprint](authentication-and-authorization.md#access-auditing)
and the destination audit event ID before launching the script. Match the ID
to a private `retry-lifecycle` entry. Compare the fingerprint with the
issuer and subject of a known account using the linked audit rules. Treat
fingerprints as sensitive. Shared credentials identify the service account
only. A crash or audit sink failure may leave no matching private entry.
The attempt still identifies the caller. Scripts receive neither field.

Retries require an identifiable authenticated principal. Rejected requests
create no script attempt. Registration and startup runs have no manual
initiator. Older attempts retain their original results without backfill.
SQLite upgrades automatically. Rerun [lifecycle.sql](../eng/sql/lifecycle.sql)
on existing SQL Server databases before upgrading.

| Outcome | Administrator action |
| --- | --- |
| Succeeded | No action required. |
| NonZeroExit | Check the numeric exit code in the provisioner documentation. |
| ScriptUnavailable | Verify the configured file exists, is accessible and is not a link. |
| LaunchFailed | Check the service identity, execute permissions and interpreter. |
| TimedOut | Check whether external work finished before adjusting the timeout. |
| ExecutionFailed | Check host process and I/O health. |
| Unconfirmed | Check for external side effects before retrying. No final result was committed. |

A successful creation commits the attempt result and event completion
together. Rejected requests and registrations without a script produce no
attempt. Earlier installations retain event status without invented
history. Recurring startup scripts record attempts separately for each
environment, including the tenant phase. Startup attempts never enable
manual replay. An administrator can also use recovery hosting with only
recurring preparation configured.

The journal retains all attempts. Review returns the latest 50 per event
and per recurring phase, newest first. Attempt numbers count from the first
recorded execution. Plan storage and backups accordingly. SQLite adds the
history table automatically and uses a separate local `assignments.db.lock`
SQLite file to serialize delivery across committed starts and results.
Stop old hosts before upgrading. Keep script output, credentials and paths
in protected external systems. CloudShell stores none of them in history.

## Review and retry

Open **Settings → Resource Management → Lifecycle events** in Resource Manager
and choose **Review lifecycle events**. Check the tenant, environment, event
ID and UTC timestamps before acting. A destination can show its parent
tenant and its own environment only. The Control Plane requires
`control-plane.configure` for both review and retry.

The most recent attempt appears with its trigger, outcome, UTC times and
attempt ID. Expand **Earlier attempts** to compare failures with later
retries. For manual retries, compare **Initiator fingerprint** and look
up **Access audit event** in the destination audit. **Initiator not
recorded** means the journal lacks attribution for that retry.
**Startup checks** lists the recurring tenant and environment
phases separately. Use the attempt ID to correlate a failure with
provisioner logs. See [preparation history](#preparation-history) for
diagnostic meanings and the review limit.

Investigate the external provisioning logs first. Choose **Retry preparation**
and **Confirm retry** for one incomplete event. Refresh clears a pending
confirmation. Read-only Resource Manager settings suppress retry controls.
The server rechecks access, scope and completion at delivery. The
[CLI](cli.md#lifecycle-events) uses the same destination checks.

## Recovery host

A creation failure still prevents normal startup. To recover, run
`dotnet CloudShell.Host.dll --lifecycle-recovery` with the affected host's
trusted assignment, journal and script configuration. Custom hosts can use
`CloudShellLifecycle.BuildRecoveryHost(builder)`. Use a protected listener
and configure `Authentication:ServiceBearer` with a trusted issuer, audience
and signing key or discovery settings. Recovery accepts validated service
bearer tokens only. It exposes the lifecycle API and configured environment
identity without starting resource providers, issuing tokens or opening the
files mount. A split shell can target that endpoint.

Correct the underlying problem before retrying. After tenant preparation
succeeds, restart normally to register a missing environment and run startup
checks. If a timeout or transport failure leaves the outcome unclear,
refresh the event before acting. A failed recurring startup check requires
repair and restart. It has no creation event to retry.

## Administrator preparation

When assigning a new tenant, a system administrator can configure the Control
Plane host to call external provisioning tools. The host reads membership from
configuration. Startup preparation runs after [creation events](#creation-events)
on the first startup and on **every restart**. A configuration reload,
resource deployment or sign-in does not run scripts.

For example, configure the following under `CloudShell:ResourceStorage` on
a tenant host.

```json
{
  "Root": "/srv/cloudshell/state",
  "FilesRoot": "/mnt/team-files",
  "FilesRootId": "team-files",
  "Preparation": {
    "TenantScript": "/opt/cloudshell/admin/ensure-share",
    "EnvironmentScript": "/opt/cloudshell/admin/ensure-environment",
    "TimeoutSeconds": 60
  }
}
```

Both scripts are optional. Omit the tenant script on tenantless hosts.
Use absolute paths to administrator-owned executables, such as executable
Unix scripts with a shebang or a Windows executable wrapper. Protect host
configuration, the scripts and their parent directories as privileged code.
These settings belong exclusively to host configuration. They have no
template, launcher resource, API, CLI or Resource Manager projection.

After admission configuration validation, the host runs tenant preparation
before environment preparation, then verifies the mount marker and allocates
storage. A tenant script could ask an external provisioner to ensure a share
exists. The environment script could request the private directory and its
ACL. Complete the mount and install the marker on the export before returning.
Keep credentials and mount privileges with the provisioner. Never create a
marker in an unverified local mountpoint.

Each executable runs directly as the host account in its own containing
directory with no arguments, closed stdin and discarded stdout and stderr.
The host clears inherited environment variables and supplies a minimal Unix
PATH or Windows SystemRoot plus the following inputs.

| Variable | Value |
| --- | --- |
| `CLOUDSHELL_ATTEMPT_ID` | Unique invocation ID in compact GUID format |
| `CLOUDSHELL_PHASE` | `tenant` or `environment` |
| `CLOUDSHELL_TENANT_ID` | Configured tenant ID or empty |
| `CLOUDSHELL_ENVIRONMENT_ID` | Environment ID during environment preparation only |
| `CLOUDSHELL_STATE_ROOT`, `CLOUDSHELL_FILES_ROOT` | Resolved absolute roots |
| `CLOUDSHELL_PARTITION` | Relative tenant directory in the first phase or full relative environment directory in the second |

Use the supplied partition for placement. Quote all inputs. Serialize
concurrent provisioning at the external service and make each step safe
to retry across environments and restarts. Return zero only when ready.
A launch error, nonzero exit or timeout stops startup. The timeout applies
per script and defaults to 30 seconds (1–300). The host attempts to stop the
process tree on timeout. It cannot undo external changes or cancel detached
tasks. Every-start scripts keep [attempt history](#preparation-history)
without suppressing future runs. There is no automatic deprovisioning.

## Live SMB verification

After restoring the solution, run
`bash eng/containers/verify-resource-storage-smb.sh` on a development machine
with Linux Docker containers and CIFS kernel support. The fixture builds a
Samba server and a Linux .NET client, publishes no ports and uses an internal
Docker network. Only run it with trusted code. The client container needs
`SYS_ADMIN` and `DAC_READ_SEARCH` to mount the disposable shares. The test
process runs as an unprivileged user. The fixture removes its containers,
network and image tags on exit.

The server provisions private directories for alpha/test, alpha/prod and
beta/test. The client mounts the same signed SMB 3.1.1 export separately
with three temporary credentials. The Control Planes share a local state root.
The tenant handler records creation locally. The environment handler checks
that record and creates the files directory and a receipt on the share.
Exclusive creation makes duplicate delivery fail the test. Recurring
preparation checks the receipt and writes a fresh one on every startup.
The test exercises the same blob key through each Control Plane, reopens it after restart, verifies the mounted bytes and
deletes it. It also checks that the two other credentials cannot read the
file or create a sibling file. This exercises server permissions and Linux
CIFS semantics. It does not validate Windows ACLs, NFS or simultaneous
writers sharing a single database.

## Provider contract

Control Plane providers inject `IResourceStorage` from
`CloudShell.Abstractions.Hosting`. Ask for a stable, lowercase purpose
and optionally an opaque resource ID. No caller-supplied path, tenant or
environment parameter is available. The resolver creates the directory.

```csharp
var journal = storage.GetStateDirectory("worker-journals", resourceId);
var output = storage.GetFileDirectory("exports", resourceId);
```

Use a dedicated purpose per provider and fixed filenames or generated
opaque keys beneath the result. Never append user-supplied paths. Use
`IUserStorage.GetDirectory("preferences")` for private files in an authenticated
Control Plane request. It resolves the admitted issuer and subject, fails
closed on missing or ambiguous identity and accepts no user ID argument.
Storage allocation itself gives no permission to operate on a resource.
Apply resource and group authorization before reads and writes. Keep
physical paths out of templates, launcher output, API payloads and diagnostics.

Use `FindFileDirectory` and `FindStateDirectory` for monitoring without
creating storage. Staged Docker ingress reads the active route from the
same private state allocation that publishes it. A missing
allocation returns null. Never install a fallback based on the working directory
when the host has assigned storage.

## Provider placement

| Consumer | Destination |
| --- | --- |
| Configuration Store, Secrets Vault, Event Broker, Device Registry | Separate local definition directories |
| RabbitMQ bootstrap credentials, generated CoreDNS files | Local state per resource |
| Materialized applications and ingress configuration | Local state per resource |
| Generated Docker Compose documents | Local state per project |
| Traefik configuration and certificates, combined-host organization dashboards | Local state |
| Container activation records and opted-in process ownership journals | Local state |
| Managed volumes, including SQL Server and RabbitMQ attachments | Files root per volume |
| Deployment packages and staging, new blob object versions | Files root |
| Environment settings and combined-host local shell preferences | Separate files per authenticated issuer and subject |

The built-in registrations select these locations in scoped mode. This
includes local launcher hosts that supply legacy provider directories.
A scoped volume's identity determines its backing directory. Existing data
at a template location is never mounted automatically. A mount requires local
execution or a provider-specific adapter. Container user IDs and host filesystem
permissions must be compatible. Provisioning does not change file ownership.

Generated Compose mounts require a registered volume. Compose uses the
same scoped volume ID as other managed attachments. Existing user-supplied
Compose files remain administrator-controlled inputs. Give separate Docker
projects unique names on a shared engine. Filesystem allocation cannot
isolate the engine itself.

A combined host uses the authenticated Blazor principal for local shell
preferences. A split routed shell uses the admitted Control Plane's user
settings. UI-host organization dashboards on a standalone shell remain
shared presentation settings for that shell.

## Coverage and migration

The Control Plane resolves its SQLite stores, audit and operator files,
platform and orchestration settings, tag colors, and managed blob index beneath
scoped local state. Deployment packages use file storage. Environment settings use separate private user files. Absolute
SQLite paths and traversal outside managed state are refused. Independent
service hosts and external databases remain administrator-owned.

Before enabling scoped storage on an existing installation, stop writers,
back up all state and plan a cutover. Scoped paths are new. No files are
automatically imported, searched in another scope or deleted. Use relative
SQLite data sources. Restore only data belonging to that destination and
recreate user settings under the correct identity. Back up both roots.
Reusing the same scope and roots reconnects retained data.

This is an allocation boundary for cooperating providers. The resolver
rejects existing redirected descendants and creates private Unix directories.
The root and its ancestors must be trusted. Protect both roots with OS
permissions. Do not let workloads modify allocation parents. A malicious
process with the host's filesystem permissions could bypass these APIs or
race filesystem checks. Use separate service accounts, mounts and runtime
sandboxing for mutually untrusted workloads. Paths explicitly supplied as
workload inputs, arbitrary application writes, OS temporary files and
container-engine storage are outside the allocator.

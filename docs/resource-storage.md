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

Use `FindFileDirectory` for monitoring without creating storage. A missing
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

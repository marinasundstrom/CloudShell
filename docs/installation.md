# Installing a CloudShell server

## Installation ownership

The combined host supports a new single-environment installation with
persistent built-in Identity and SQLite. A standalone environment has no
tenant. An environment assigned to a tenant requires explicit membership.
Existing installations, external sign-in, shared databases and additional
Control Planes continue to use [host configuration](hosting-model.md).
Local launchers and `cloudshell run` keep their own startup behavior.

`CloudShellInstallationSetup` is a host-only operation. No management API
accepts initial administrator credentials or storage paths. Host integrations
load the committed assignment before calling `AddCloudShellControlPlane`,
including for lifecycle commands. The administrator chooses installation,
tenant and environment IDs and whether to enable built-in CLI login.
Use stable ASCII identifiers up to 100 characters with letters, digits,
dots, underscores and hyphens.

## State and recovery

The host keeps installation metadata under `.cloudshell/installation`
relative to its content root. Set `CloudShell:SetupDirectory` on the host
to use a persistent private directory outside the web root. Keep the same
content root and settings for setup, normal startup and disaster recovery.
Restrict the directory and its parents to the service owner. Back up
the assignment with its databases and any configured external storage.

- Before preparation, setup records the immutable plan and a random
  administrator ID in `pending.json`. Credentials are never written to
  the plan. Normal startup refuses an unfinished plan.
- The [storage allocator](resource-storage.md) uses the configured state
  root or data directory, defaulting to `data` under the setup directory.
  Configure mounted files, mount checks and preparation handlers on the
  host before installing. Setup runs the existing lifecycle and startup
  handlers, checks file allocation and initializes both databases.
- The first administrator and role assignment share an Identity database
  transaction. On success the host renames the pending file to
  `installation.json`. Normal startup disables public account setup.
  If publication was interrupted after creation, supply the original
  administrator credentials on retry. External work cannot be rolled back.
- For a tenant, the host admits that user's Identity cookie and, if enabled,
  its built-in bearer identity. Other accounts need separate
  [environment membership](authentication-and-authorization.md#tenant-membership-and-environment-admission)
  and resource permissions. Additional host-configured member entries can
  use numeric keys. The installer reserves `setup-cookie` and `setup-bearer`.
- Startup reloads the assignment for every run. Do not edit the assignment
  to rename an environment, switch tenants or move data. Setup provides
  no migration or reset operation. Keep configured provider settings
  consistent across restarts.

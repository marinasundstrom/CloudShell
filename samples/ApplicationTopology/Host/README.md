# CloudShell Application Topology Sample

This sample is the broad local-development MVP proof. It declares a resource
model topology for an ASP.NET Core frontend, ASP.NET Core API, Configuration
Store, Secrets Vault, SQL Server, SQL database, storage, volume, host
configuration source, and local DNS name mapping.

## Prerequisites and startup

Use the .NET SDK selected by the repository `global.json`, a running Docker
engine (`docker info`), and available ports 5104 (CloudShell), 5218 (frontend),
21422 (API), 14334 (SQL Server), 5139 (settings), and 6139 (secrets).
SQL Server requires an engine capable of running its Linux amd64 image; on
Apple Silicon enable amd64 emulation in Docker Desktop.

Run from the repository root. `dotnet run` restores/builds the host; starting
resources builds the child projects. No credential edits are needed:

```bash
dotnet run --project samples/ApplicationTopology/Host -- --urls http://localhost:5104
```

Open Resource Manager at:

```text
http://localhost:5104/resources
```

The workload resources initially remain stopped. In Resource Manager, start
**Frontend** with automatic dependency startup enabled. This starts SQL Server,
the database, settings, secrets, and API before the frontend. The first SQL
Server start may take several minutes while Docker downloads the image.

Verify the running workload:

```bash
curl --fail http://localhost:21422/settings
curl --fail http://localhost:21422/message
curl --fail http://localhost:21422/database
curl --fail http://localhost:5218/upstream
```

The database response proves SQL access; `/upstream` proves frontend-to-API
service discovery. Inspect Logs, Traces, and Metrics on the application
resources. Stop Frontend and API before their backing services, or use Ctrl+C
for graceful host shutdown. Data under `Host/Data/` survives shutdown.

Local DNS reconciliation is optional. To inspect its output without changing
the system hosts file, set `CLOUDSHELL_LOCAL_HOSTS_FILE` to an absolute writable
scratch file before launching. A scratch file does not make the DNS name
resolvable; use the localhost URL above.

This remains a custom host sample because it configures seeded settings and
secrets services, the development identity authority, and SQL runtime options.

The SQL smoke tests set `ApplicationTopology__SqlServer__ContainerName` and
`ApplicationTopology__SqlServer__DataPath` to use a unique container and a
temporary data directory. They leave the local development database intact.

## SQL Server on a remote Docker host

When the sample runs in a VM and Docker uses an SSH context on the host
machine, CloudShell infers the service hostname and publishes ports on all
interfaces of the remote Docker host. Local Docker keeps loopback publication.
To override the hostname or restrict publication to one interface, for example:

```bash
CloudShell__Docker__ServiceHost=sql-host.example.com \
CloudShell__Docker__PortBindAddress=192.0.2.10 \
dotnet run --project samples/ApplicationTopology/Host -- --urls http://localhost:5104
```

Use the hostname or address reachable from the VM and the corresponding
interface IP on the Docker host. The Docker CLI uses its active context unless
`CloudShell__Docker__Endpoint` selects another engine. SQL data still uses a
bind mount. If needed, set `ApplicationTopology__SqlServer__DataPath` to an
absolute path that the Docker host can mount and the SQL Server container can
write to. Stop and start the SQL Server resource to recreate any container
that was published with the previous binding.

To exercise a dedicated graph host, set
`ApplicationTopology__SqlServer__ContainerHost__Endpoint` (for example
`ssh://docker-host.example.com`). Optional `ServiceHost` and
`PortBindAddress` overrides belong in that same section. See [Container Hosts](../../../docs/resources/container-hosts.md#docker-service-connectivity).

## Declared Resources

The host declares these Resource Definitions-backed resources:

- The implicit default storage and container host resources
- `cloudshell.volume:application-topology-sql-data`
- `application.sql-server:application-topology-sql-server`
- `application.sql-database:application-topology-db`
- `configuration.store:application-topology-settings`
- `secrets.vault:application-topology-secrets`
- `configuration.host:application-topology-host-settings`
- `application.dotnet-app:application-topology-api`
- `application.dotnet-app:application-topology-frontend`
- `cloudshell.dnsZone:application-topology-local`

The frontend references the API through `project.references` and service
discovery. The API references the Configuration Store, Secrets Vault, and SQL
Server through typed provider-owned resource references, not `DependsOn` as a
service-discovery mechanism. `DependsOn` remains startup ordering intent.

## Runtime Behavior

The sample keeps focused runtime seams where behavior is still sample-specific.
These are accepted local-development MVP bridges: they let the topology run
through the Resource model while the same concepts are later moved behind
durable provider runtime packages or future execution agents. They should not
be treated as user-authored resource state.

- The provider-owned local SQL Server Docker runtime starts the SQL Server
  container for the `application.sql-server` resource and resolves the
  storage-backed volume declaration into a bind mount.
- The provider-owned SQL Server credential endpoint at
  `/api/sql-server/v1/credentials` issues short-lived SQL logins for callers
  with a matching CloudShell resource identity grant. The API receives
  `CLOUDSHELL_SQL_CREDENTIAL_ENDPOINT` through its SQL Server resource
  reference instead of hard-coding the provider route in the sample.
- The API receives standard `CLOUDSHELL_IDENTITY_*` workload credential
  variables through its declared `WithIdentity(...)` binding instead of
  hand-authoring those variables in the sample resource definition.
- Configuration Store and Secrets Vault start through provider-owned runtime
  controllers with seeded sample data.
- ASP.NET Core API and frontend resources start through the Resource model
  ASP.NET Core project runtime controller.
- Local DNS name mapping is reconciled through the local host-name publisher.
  Set `CLOUDSHELL_LOCAL_HOSTS_FILE` to keep the proof non-mutating.

These seams are transitional. The sample should keep proving the workload path
while durable provider runtime implementations replace sample-local code.

## Verification Focus

Current smoke coverage verifies:

- Resource Manager projection without old provider records.
- Storage -> volume -> SQL Server -> database relationships.
- Configuration Store and Secrets Vault runtime startup and authenticated API
  reads.
- API settings/secrets consumption through CloudShell clients.
- SQL credential materialization and API `/database` access.
- Frontend-to-API service discovery through `/upstream`.
- Local DNS name-mapping reconciliation to a configured hosts file.
- SQL Docker container cleanup on stop and graceful host shutdown.

The local DNS resource maps `app.application-topology.cloudshell.local` to the
frontend HTTP endpoint. Set `CLOUDSHELL_LOCAL_HOSTS_FILE` to inspect generated
host settings without modifying the system hosts file.

Runtime state is stored under `samples/ApplicationTopology/Host/Data/` and is
ignored by git.

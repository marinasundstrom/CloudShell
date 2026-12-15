# CloudShell Container Host Sample

This sample shows the minimal resource graph flow for a container-backed SQL
Server service shape.

CloudShell has two usage modes:

- Local dev orchestrator: the default orchestrator runs resources locally.
  Container resources use the default Docker host unless a resource calls
  `WithContainerHost(...)`.
- On-premise mode: an orchestrator such as Docker Compose owns lifecycle,
  networking, and exposure for the resource graph.

## SQL storage and lifecycle

The SQL Server resource `application.sql-server:sql-server` exposes a local
`tds` endpoint and mounts the directory-backed volume
`cloudshell.volume:sql-data` at `/var/opt/mssql`. The local Docker runtime
creates the host directory before starting SQL Server.

Local runs use `./Data/storage/sql-server` and the container name
`cloudshell-container-host-sql-server`. Override these with
`ContainerHost__SqlServer__DataPath` and `ContainerHost__SqlServer__ContainerName`.
Use a separate data directory for each concurrently running SQL Server.

The Docker smoke tests use a unique container and temporary directory per
host. They inspect the writable bind mount on start and restart, verify
container removal on stop, and check graceful host shutdown separately.

The Docker adapter retries once if the daemon cannot see a newly created
bind mount, removing the failed container before it retries. The SQL resource
uses a `ControlPlaneScoped` lifetime, so graceful shutdown removes the
container and keeps the local development data directory.

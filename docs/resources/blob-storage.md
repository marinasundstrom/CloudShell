# Blob Storage

CloudShell Blob Storage is a preview HTTP service for application files such
as invoices, images and exports. Each configured container holds named
binary objects. The service runs on one host with local SQLite and needs no
external storage server. For applications that require mounted paths, use
[Storage and Volumes](storage-and-volumes.md).

## Server and local hosting

CloudShell runs the same implementation on a server and on a developer's
machine. Both use the native HTTP API, a local SQLite index, immutable files
and conditional writes. There is no separate emulator. A workload sees a service URL and a
container name. Physical placement belongs to the host administrator.

### Managed provisioning

Set `CloudShell:BlobStorage:ManagedEndpoint` to the Control Plane's public
base URL (HTTPS or loopback HTTP). Enable the built-in authority or configure
service bearer validation with issuer, audience and verification keys. Use
distinct credentials and audiences per destination. The Control Plane maps
the storage API on its existing listener. The setting does not open a port.

Register a blob container pointing at that base URL through Resource Manager,
a launcher or a template. The live graph and registration supply the allowlist.
No second process or static container list is needed. A different endpoint
remains an independent service reference. Removing the registration stops
access without purging data. Registering the same name again in that partition
makes retained objects accessible to its grantees.

On a [scoped host](../resource-storage.md), CloudShell allocates the
SQLite index beneath local state and new object files beneath the files
root for that tenant and environment. Set `CloudShell:ResourceStorage:FilesRoot`
to a persistent mounted directory to keep object bytes on another disk or
a network share. Keep the SQLite index on local storage. The service uses
the same implementation for an environment without a tenant. An unscoped host uses the `local` subdirectory
of `CloudShell:BlobStorage:Directory` (default `Data/managed-blobs`). Relative
managed paths use `CloudShell:DataDirectory` or the content root.
Restrict filesystem access to the service account and back up the data.

### Automatic workload identity

Enable `Authentication:BuiltInAuthority:Enabled` and configure its issuer and
audience. In a Control Plane host with the built-in resource providers, use
the following inside `DefineResources` with the configured managed base URL.

```csharp
var orders = resources.AddBlobContainer("orders", endpoint);
var reader = resources.AddJavaScriptApp("reader", "src/reader")
    .WithReference(orders)
    .WithManagedBlobIdentity();
orders.Allow(reader, BlobContainerResourceOperationPermissions.Read);
```

The helper in `CloudShell.ControlPlane.Hosting` binds the built-in provider
`identity:managed-blobs` and requests startup provisioning. Existing launcher
identity declarations can use this provider ID and startup flag. The host
generates a random secret per provisioned client in memory. Restart workloads
with the host to receive fresh credentials. Project runtimes receive the
standard `CLOUDSHELL_IDENTITY_*` environment variables for client credentials
at `/api/auth/v1/token`. The reference alone grants no permissions.
A reader needs no inventory permission. Where environment admission is
enabled, also admit the workload's built-in issuer and client ID as a member.
For other identity providers, use their normal provisioning and grants.

## Run the service independently

Use a separate instance, directory and bearer audience per environment.
Configure these settings through the service host. This example uses an
existing OpenID Connect issuer. Substitute your tenant's issuer and audience.

```sh
export CloudShell__BlobStorage__Directory="$HOME/.cloudshell/team-blobs"
export CloudShell__BlobStorage__Containers__0=orders
export Authentication__ServiceBearer__Enabled=true
export Authentication__ServiceBearer__Authority=https://identity.example.test/realms/team
export Authentication__ServiceBearer__Issuer="$Authentication__ServiceBearer__Authority"
export Authentication__ServiceBearer__Audience=team-test-storage
dotnet run --project CloudShell.BlobStorageService -- --urls http://127.0.0.1:5088
```

For offline validation, supply the authority's **public** PEM key through
`Authentication:ServiceBearer:SigningKeyPem` in place of authority discovery.
Keep the issuer and audience configured. The service uses CloudShell's
existing bearer validation. Use TLS outside loopback and protect the database
directory and temporary storage with host access controls.

The service defaults to `Data/blobs` under its content root. To containerize
it, build `CloudShell.BlobStorageService/Dockerfile` from the repository root,
mount a writable persistent directory at `/app/Data/blobs` and configure the
same settings with the corresponding container path. The image exposes port
8080. Anonymous `GET /healthz` checks service availability.

Container names have 1–63 lowercase ASCII letters, digits or hyphens and
start with a letter or digit. Set one indexed configuration entry per
container. Restart to change the allowlist. Removing a name disables access
and retains data. Reusing the name exposes those same objects to its grantees.

## Resource model

Register a container by its exact service name and base URL.
The default storage provider accepts the following template.

```yaml
name: team-files
resources:
  - type: cloudshell.blob-container
    name: orders
    endpoint: https://storage.example.test
```

The canonical resource ID is `cloudshell.blob-container:orders`. Use HTTPS
or loopback HTTP. Credentials, queries and fragments are rejected. The
Storage resource projects a `blobs` endpoint with the container list address.
The Control Plane persists the declaration. For an independent service, applying or
removing a declaration leaves the service allowlist and stored objects unchanged.

An application reference supplies service discovery and the variables
`CLOUDSHELL_BLOB_ORDERS_ENDPOINT` and `CLOUDSHELL_BLOB_ORDERS_CONTAINER` to
the .NET, JavaScript, Java, Python and Go runtime resolvers. Grant permissions
separately with the existing resource identity mechanism. Never put a storage
token in an endpoint or template.

## Launchers

All five launchers emit the same template resource. Pass the returned
handle to the consuming application's reference builder.

| Launcher | Declaration |
| --- | --- |
| C# | `resources.AddBlobContainer("orders", endpoint)` |
| TypeScript | `app.addBlobContainer("orders", endpoint)` |
| Python | `app.add_blob_container("orders", endpoint)` |
| Java | `app.addBlobContainer("orders", endpoint)` |
| Go | `app.AddBlobContainer("orders", endpoint)` |

For example, the C# graph can declare a reader as follows.

```csharp
var orders = resources.AddBlobContainer("orders", "https://storage.example.test");
var app = resources.AddJavaScriptApp("frontend", "src/frontend").WithReference(orders);
orders.Allow(app, BlobContainerResourceOperationPermissions.Read);
```

The consumer needs an identity and an issuer trusted by the storage service.
The destination validates the reference when applying the template.

## Authorization

Issue a token with a `cloudshell.resource-permission` claim per grant.
Use `ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue`
with resource ID `cloudshell.blob-container:orders` and the appropriate
`BlobContainerResourceOperationPermissions` constant.

| Operation | Permission |
| --- | --- |
| List, inspect, download | `CloudShell.Storage/containers/blobs/read/action` |
| Create or replace | `CloudShell.Storage/containers/blobs/write/action` |
| Delete | `CloudShell.Storage/containers/blobs/delete/action` |

These are independent grants. Existing resource claim wildcard rules apply.
Invalid or missing credentials return 401. A missing grant, unconfigured
container or missing object returns 404. The service checks signed claims on
each request. Changes to grants take effect with new tokens. Use short token
lifetimes and keep bearer credentials out of templates, logs and URLs.

## HTTP contract

The preview base path is `/api/storage/v1/containers/{container}/blobs`.
Names are case-sensitive, nonempty UTF-8 strings up to 1,024 bytes with no
control characters. URL-encode them as query parameters. Slashes and dots
are part of the name and never resolve to filesystem paths.

| Method and suffix | Result |
| --- | --- |
| `PUT /content?name=reports%2Fapril.csv` | Send raw bytes and optional Content-Type. Returns object metadata and a new quoted ETag. |
| `HEAD /content?name=reports%2Fapril.csv` | Inspect length, media type, Last-Modified and ETag. |
| `GET /content?name=reports%2Fapril.csv` | Stream an attachment. Supports byte ranges and conditional reads. |
| `GET ?prefix=reports%2F&limit=100` | Return `items` sorted by name and a nullable `next` cursor. Pass that name as `after` on the next request. Limit is 1–1,000. |
| `DELETE /content?name=reports%2Fapril.csv` | Remove the object and return 204. |

Metadata contains `name`, `length`, `contentType`, `eTag` and `lastModified`.
PUT replaces by default. Send `If-None-Match: *` for creation only, or
one `If-Match` ETag on PUT or DELETE to guard against lost updates.
A failed condition returns 412. A single upload can contain at most 64 MiB.
Larger requests return 413. The service streams each upload to a new file
with a generated version ID, flushes it and publishes that version in a
conditional SQLite transaction. A reader pins the selected version before
the previous file can be retired. List pages reflect live state between
requests. An unavailable or truncated object file returns 503.

### Operating the store

Run one writer service per index. Standalone and unscoped installations keep
new files in `objects` alongside `blobs.db`. Existing inline SQLite objects
remain readable and switch to files when replaced. Back up the entire store
before upgrading. Older servers cannot read file-backed rows. Stop writes
before copying or restoring the index and its corresponding files together.

The files root must support exclusive creation, durable flushes and stable
open file handles. Ensure the intended mount is available before starting
the host. A crash or failed cleanup can leave an unreferenced file. Deletion
removes the index entry and attempts to remove the old version. There is no
background garbage collector or secure erasure guarantee.

## Resource Manager

Choose **Create → Blob Container** in Resource Manager. Enter the
container name, its resource group and the service base URL. Review the
template and register the reference. Open **Blobs** to filter by name prefix,
page through metadata, download files or upload a new object. Leave the object
name blank to use the file name. Uploads are create-only. Deletion requires
confirmation and uses the listed ETag so a replacement survives a stale delete.

Registration uses the usual destination template permissions. The pane checks
the current resource and group against the corresponding data permission
before each operation. Read permits browsing and download. Write permits
upload. Delete controls appear only for readable objects. Object bytes transit
the interactive UI during transfers. The pane buffers downloads in memory.

For a combined host with managed storage, the pane uses the configured
managed URL and built-in authority automatically. For an independent service,
set `CloudShell:BlobStorage:Endpoint` on the shell to
the trusted service base URL and `CloudShell:BlobStorage:Audience` to the
service audience. The registered base URL must match. Configure CloudShell's
built-in authority and give the storage service its issuer, audience and
public verification key. The shell issues a bearer token limited to one
container and operation. It disables redirects and never uses a credential
supplied by a template.

For a routed shell, use the HTTPS Control Plane catalog base URL as the
managed endpoint. The built-in UI registers an `IBlobStorageConnection`
keyed by `typeof(ICloudShellEnvironmentBinding)`. The admitted binding
implements `IManagedBlobStorageBinding` and lends the caller a client for
one container and operation. It checks the destination, URL path and method
before obtaining a delegated credential. The remote service enforces
membership and data grants for each request. Signing out or changing
environment invalidates the connection. There is no UI-host fallback.
Independent services on other origins require a custom keyed adapter with
separate service credentials.

## CLI

Set `CLOUDSHELL_BLOB_TOKEN` through your credential manager with a token
for the storage audience. Supply a trusted service base URL explicitly.
The CLI ignores Control Plane credentials for object transfers and disables
redirects. Use `cloudshell resource show cloudshell.blob-container:orders`
to inspect the registered resource. Verify the destination before sending
storage credentials.

```sh
endpoint=https://storage.example.test
cloudshell blob upload orders reports/april.csv april.csv --endpoint "$endpoint" --content-type text/csv
cloudshell blob list orders --endpoint "$endpoint" --prefix reports/
cloudshell blob download orders reports/april.csv copy.csv --endpoint "$endpoint"
cloudshell blob delete orders reports/april.csv --endpoint "$endpoint" --if-match "$etag"
```

Upload creates a new object. To replace it, supply `--if-match` with
the quoted ETag from upload or list output. Both commands emit one JSON
object per line. Download preserves existing files. Delete is unconditional
unless you pass `--if-match`. Exit codes are 0 for success, 1 for failed
operations and 2 for usage errors.

## .NET client

Reference `CloudShell.BlobStorage.Client`. Supply an HttpClient with the
service base address ending in a slash and a bearer handler for the storage
audience. The caller owns the HTTP client, credential renewal and destination
stream. Upload takes ownership of the source stream. Failed HTTP operations
throw `HttpRequestException` with the response status, including 412 for
a stale ETag.

```csharp
using CloudShell.BlobStorage.Client;

var orders = new BlobContainerClient(http, "orders");
var uploaded = await orders.UploadAsync(
    "reports/april.csv", File.OpenRead("april.csv"), "text/csv", createOnly: true);

await foreach (var item in orders.ListAsync("reports/"))
    Console.WriteLine($"{item.Name} ({item.Length} bytes)");

await using var copy = File.Create("download.csv");
await orders.DownloadToAsync(uploaded.Name, copy);
```

To remove the same version later, call
`await orders.DeleteAsync(uploaded.Name, uploaded.ETag)`. Listing follows
the service cursor automatically.

## Verification

Build the solution and install Playwright Chromium for the optional browser
test. Run the storage suite with both executable and browser coverage.

```sh
dotnet test CloudShell.BlobStorageService.Tests -p:BrowserTests=true
```

The tests use temporary storage and signed tokens over loopback. The browser
fixture mounts the Blobs pane with a test resource manager and a real service.
It verifies binary upload, download, stale deletion protection and deletion
after refresh. Separate rendering tests cover denied and untrusted destinations.
The routed test runs two live HTTPS Control Planes and separate shell scopes
with a test token issuer. It checks the same container in both environments,
permission loss, invalid membership, audience mismatch and logout.

## Scope and parity

The service owns object bytes, ETags, listing and data access. The resource
ID above scopes a grant. Managed and independently hosted services share
the same handlers and local store.
Future providers and SDKs must preserve container isolation, binary content,
literal key semantics, pagination, atomic conditional writes and error
status codes. Keep data transfer outside resource inventory and diagnostics.

This preview has no replication, object version history, public links,
resumable uploads, quotas or automatic backup. Provide host-level encryption
and backups. Azure Blob and S3 clients use different wire protocols.

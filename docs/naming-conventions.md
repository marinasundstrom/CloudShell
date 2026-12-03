# Naming Conventions

CloudShell follows cloud-platform naming terminology:

```csharp
Resource.Id          // immutable platform identity or derived resource path
Resource.Name        // scoped unique resource name, such as "api" or "orders--api"
Resource.DisplayName // optional presentation label, such as "Orders API"
```

Resource Manager can show `DisplayName` as the primary label when display
names are enabled, but `Name` remains the scoped addressable name.

## Resource ID

`Resource.Id` is the immutable identity CloudShell uses internally and across
Control Plane APIs. It may be a GUID, a provider-derived resource path, or a
typed path derived from resource type plus name.

Examples:

```text
application:api
configuration:sample-app
secrets-vault:sample-app
docker:engine
```

Use resource IDs for durable references:

- dependencies
- permissions
- activity logs
- DNS/name mapping targets
- provider state
- Control Plane API calls
- automation

## Resource Name

`Resource.Name` is the scoped unique name users and programmatic declarations
normally provide. For example:

```text
api
orders--api
sample-app
```

Provider and resource-type APIs derive the internal resource ID from the name
when needed. For example, an application named `api` can become
`application:api`, while a Configuration Store named `sample-app` can become
`configuration:sample-app`.

The Resource Manager create UI should ask for **Name**, not Resource ID. It
does not expose display-name editing for MVP management workflows.

## Display Name

`Resource.DisplayName` is an optional presentation label. Display names are
useful during local development and demos when the scoped name is terse:

```text
Name: orders--api
DisplayName: Orders API
```

Display names must not be used as durable addresses. They can change without
changing the resource identity, dependencies, permissions, provider state, or
automation targets.

Programmatic declarations should use `.WithDisplayName(...)` only when a
friendly label adds value.

For now, display names are a local-development and programmatic-declaration
affordance. Managed Resource Manager UI flows should keep users focused on the
resource name and treat display names as read-only presentation metadata when a
provider or declaration supplies one.

## Optional Hierarchy Separator

When a name needs to map cleanly into JSON configuration, environment
variables, DNS-safe names, or systems where `:` has special meaning or is not
accepted, `--` is a useful optional hierarchy separator.

Examples:

```text
orders--api
orders--worker
orders--configuration
```

This fits well with configuration paths because a setting or secret can be
defined in `appsettings.json` using normal JSON hierarchy and later resolved
or overridden by Configuration Store or Secrets Vault clients.

For example:

```json
{
  "Orders": {
    "Api": {
      "BaseUrl": "http://localhost:5080"
    }
  }
}
```

A team may choose names such as:

```text
Resource name: orders--api
Configuration key: Orders--Api--BaseUrl
Secret name: Orders--Api--ClientSecret
```

When Configuration Store and Secrets Vault values are loaded through the
CloudShell `IConfiguration` integrations, `--` maps to the .NET configuration
path delimiter `:`. This keeps service-backed values compatible with the
hierarchical JSON shape and the Azure-style secret-name convention.

For example, this persisted entry or secret name:

```text
Orders--Api--BaseUrl
```

is available to application code as:

```csharp
Configuration["Orders:Api:BaseUrl"]

var baseUrl = Configuration.GetValue<string>("Orders:Api:BaseUrl");

var baseUrl = Configuration
    .GetSection("Orders:Api")
    .GetValue<string>("BaseUrl");
```

The convention is user-controlled guidance, not a platform requirement.

## Provider-Owned Restrictions

CloudShell does not impose one global character policy for every resource
name, provider, cloud, or deployment target. A provider can apply stricter
validation when its backing system needs it. For example, an Azure deployment
provider may need different rules than a local development provider, and a DNS
provider has different constraints than a configuration provider.

The built-in Configuration Store and Secrets Vault intentionally follow
different conventions:

- Configuration Store keys are broad, App Configuration-style keys. The
  built-in provider rejects empty names, `%`, `.`, `..`, and control
  characters, while allowing `:` for direct .NET configuration paths and `--`
  for portable hierarchy names.
- Secrets Vault secret names are Key Vault-style names. The built-in provider
  accepts 1-127 ASCII letters, digits, and hyphens only. Use `--` for
  hierarchical configuration names because `:` is not a valid Secrets Vault
  secret-name character.

References:

- [Azure App Configuration key-value store](https://learn.microsoft.com/en-us/azure/azure-app-configuration/concept-key-value)
- [Azure Key Vault configuration provider for ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/security/key-vault-configuration)
- [Azure Key Vault keys, secrets, and certificates overview](https://learn.microsoft.com/en-us/azure/key-vault/general/about-keys-secrets-certificates)

## Typed Resource IDs

CloudShell provides a `ResourceId` value object for resource-ID construction
and validation. New code should prefer that value object at normalization
boundaries instead of passing raw strings through unrelated layers. Existing
manager interfaces still accept strings while the model migrates.


## Backing containers

Resource providers and resource type providers should use the built-in
`ResourceContainerNames` helper from `CloudShell.Abstractions.ResourceManager`
when they create containers. Supply the immutable resource ID, addressable name,
environment, stable instance ID when available, and a short role such as
`server`, `proxy`, `configuration-store`, or `replica-3`:

```csharp
var name = ResourceContainerNames.Create(
    resourceId, resourceName, scope.EnvironmentId,
    "server", instanceId: scope.InstanceId);
```

The default is `cloudshell-<environment>-<resource-name>-<identity>-<role>`.
Readable segments use lower-case ASCII and a stable identity suffix distinguishes
otherwise identical/truncated names. Roles are lower-case ASCII identifiers of up
to 32 characters. A provider may supply its host's maximum length; this is a
host integration constraint, not user-configurable naming policy. Resource names,
IDs, display names, and templates are not changed by runtime sanitization.

This is the default convention, not a configurable naming-strategy framework.
Explicit caller-owned names and host-required naming remain supported. Do not
invent Docker Compose projects, pods, or networks to represent CloudShell groups.
Attach ownership labels independently of readable names; labels and names do not
provide authorization or tenant isolation.

Before changing an existing provider's default, discover existing containers and
verify ownership. When a host environment scope is registered, matching instance
and environment labels are required as well as the owner resource ID; an older
container without those labels requires explicit ownership reconciliation. Adopt
a single owned legacy/current name, including a previous
readable resource name, or stop with a diagnostic when discovery fails, ownership
conflicts, or multiple containers match. Never treat a failed inspection as proof
that a container is absent. Configuration Store, Secrets Vault, and Device Registry
backing services now follow this rule through the shared container runtime.
The internal `IContainerHostRuntime.ListContainerNamesAsync` adapter operation
includes stopped containers; unsupported adapters return a diagnostic rather than
allowing duplicate creation. Provider adapters must implement both name discovery
and owner-verified inspection. The common command adapter maps discovery to each
supported host's native listing operation.

The convention is implemented in container apps, the three backing web-service
runtimes above, and automatically named RabbitMQ brokers. RabbitMQ lifecycle and
log access discover legacy names and renamed current containers, requiring matching
managed-resource labels and, when registered, instance/environment labels. Brokers
without verifiable labels require explicit reconciliation. Unscoped hosts use a
content-root identity fallback; registered hosts use their stable instance identity.
Traefik also uses the shared convention with the `ingress` role. It uses the
registered environment/instance, or a full configuration-directory identity when
standalone. Before start, stop, or delete, it discovers both the old ID-derived
name and the current identity suffix and verifies managed-resource and scope
labels. Existing unlabeled Traefik containers require manual reconciliation;
matching a name alone never authorizes removal. The provider-owned
`ITraefikContainerCommandRunner` preserves selection of the configured Docker host
and allows command execution to be supplied by a host. It does not introduce
native grouping or a configurable naming strategy.
SQL Server runtime mappings can omit the container name through
`LocalSqlServerDockerRuntimeOptions.AddServer(resourceId, configure)`. They use the
shared convention with a `sql-server` role and a 63-character limit. Start, stop,
and restart discover the stable identity suffix and verify managed-resource and
scope labels before using an existing container, including after resource renames.
Registered hosts use instance/environment identity; standalone hosts use their
content-root scope. Explicitly named SQL/container runtime definitions retain
their current names. Keep an existing explicit mapping while its container exists;
this path does not automatically migrate arbitrary explicit names. No user-authored
template field or API resource ID is introduced for these runtime names; launchers and other language SDKs should let
the runtime generate them unless explicit host integration requires a name.

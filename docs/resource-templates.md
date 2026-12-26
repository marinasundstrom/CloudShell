# Resource Templates

Resource templates are the user-facing desired-state authoring format for the
Resource model. A template is a small envelope around one or more
`ResourceDefinition` entries. It is not an orchestrator deployment artifact and
it is not a second provider-specific template system.

The Resource Manager apply path owns template orchestration: it validates the
envelope, applies each resource definition through the resource graph and the
owning resource type provider, then lets deployment planning decide whether the
accepted resource-state change requires runtime materialization.

For built-in type IDs, accepted authoring attributes, and YAML examples, see
[Built-in resource types](resources/resource-types.md).

## Template Shape

The preferred authoring format is YAML:

```yaml
resources:
  - type: application.container-app
    name: api
    image: api:latest
    replicas: 3
```

YAML resource entries use the author-friendly `type` alias for
`ResourceDefinition.TypeId`. The equivalent JSON projection uses the same
document shape:

```json
{
  "name": "local",
  "resources": [
    {
      "name": "api",
      "type": "application.container-app",
      "image": "api:latest",
      "replicas": 3
    }
  ]
}
```

The file-level envelope accepts an environment ID and metadata.
The apply request supplies the mode. The inner resource entries should stay
based on `ResourceDefinition` so add-resource flows, edit-resource flows,
exports, imports, and file-based apply all use the same resource-state model.
YAML and JSON are both supported through the shared Resource model serializer;
YAML is the default when a file extension does not explicitly select JSON.
Serialized templates should contain only canonical document fields. Computed
CLR convenience properties such as `resourceAttributes`,
`resourceAttributeValues`, `effectiveResourceId`, and `capabilityPayloads`
must not appear in authored or exported templates.

Attribute IDs identify provider-owned schema fields. Resource type definitions
can declare authored paths that differ from those IDs; for example,
`application.container-app` exports the canonical `container.image` attribute
as the root `image` field, while log sources still use the meaningful
`logs.sources` group. The serializer flattens authored paths back to canonical
IDs before validation and provider execution. The older `attributes` wrapper
and full dotted names such as `container.replicas` remain valid input forms,
but exported templates prefer descriptor paths beside fixed resource fields by
default. If an attribute group name collides with a fixed resource field such
as `metadata` or `operations`, keep that attribute under the `attributes`
wrapper.

Resource-id references can use the compact `resourceId` form in templates. For
example, `dependsOn: [{ resourceId: cloudshell.container-host:default }]`
projects back to the full Resource model reference with `relationship:
dependsOn` and `addressingMode: resourceId`. Use the full shape only when a
reference needs extra relationship, type, provider, or addressing details.

### Identity And Access Attributes

Resource identity and access grants are authored as ordinary resource
attributes so every launcher and language SDK can emit the same template
shape. The resource that owns the identity carries `identity.*` attributes.
The target resource that receives inbound access carries `access.grants`.

```yaml
resources:
  - type: application.executable
    name: api
    identity:
      kind: provider
      providerId: identity:development
      name: api-service
      subject: application.executable:api
      provisionOnStartup: true
      scopes:
        - configuration.read

  - type: configuration.store
    name: settings
    access:
      grants:
        - principal:
            kind: resourceIdentity
            id: application.executable:api/identities/api-service
            providerId: identity:development
            sourceResourceId: application.executable:api
            sourceIdentityName: api-service
          permission: CloudShell.Configuration/stores/settings/read/action
```

These attributes are CloudShell Resource Manager declaration metadata. They do
not contain provider-native credentials. Resource-type providers remain
responsible for mapping CloudShell grants to native users, roles, permissions,
or tokens when that runtime supports reconciliation. For example, RabbitMQ and
SQL Server can maintain their own provider-specific connection settings and
broker/database-native accounts while still using `identity.*` and
`access.grants` for CloudShell traceability and audit intent.

## Apply Semantics

Applying a template means applying resource intent:

1. Resource Manager receives one or more `ResourceDefinition` entries.
2. The Resource Graph resolves identities, references, class/type defaults,
   attributes, capabilities, and operations.
3. The owning resource type provider validates and accepts or rejects the
   proposed resource state.
4. Accepted state is committed to the Resource Graph.
5. Deployment planning decides whether runtime state must change.
6. The orchestrator materializes runtime changes when needed.

This keeps resource authoring separate from runtime orchestration. Users
declare resources and the state they want those resources in. They do not need
to author orchestrator deployments, orchestrator services, replica groups, or
runtime replicas for normal workflows.

For example, changing a container app image should be an incremental resource
definition:

```yaml
resources:
  - type: application.container-app
    name: api
    image: ghcr.io/example/api:20260629.1
```

Changing the requested replica slots is the same resource-state operation:

```yaml
resources:
  - type: application.container-app
    name: api
    replicas: 4
```

The container app provider and Resource Manager deployment controller decide
how those accepted changes affect the internal orchestrator service, replica
group, routing bindings, load balancer, runtime replicas, readiness gates, and
cleanup policy.

The public apply contract is `ResourceTemplateApplyRequest`. It carries the
template and an apply mode:

- `CreateOrUpdate` is the default for template apply. Missing resources are
  created, and matching resources are updated incrementally.
- `UpdateExisting` only updates resources already present in the graph. Missing
  targets produce diagnostics and do not mutate graph state.
- `CreateOnly` only creates missing resources. Existing targets produce
  diagnostics and do not mutate graph state.

In all modes, provider validation runs before graph state is committed.
Runtime reconciliation runs only after accepted state has been committed.

### Deployment preview

In **Resource Manager → Templates**, select **Preview changes** after pasting
the document. Review the environment, group, mode and proposed creates,
updates or unchanged graph resources. Diagnostics can block reviewed apply.
**Apply template** submits the review token for the current preview. Editing,
clearing or replacing the document or switching formats clears the preview.
Preview again to protect the edited submission. [CLI](cli.md#apply-resource-templates)
uses the same operations.

Preview uses the destination planner and apply permissions. It skips commit,
registration, metadata writes, provisioning, notifications and runtime work.
Change kinds describe graph attributes and capabilities. An unchanged resource
can still receive registration or declaration changes during apply. Preview
does not check image availability or guarantee runtime readiness. Tokens are
process-local. Preview again after a restart, routing to another process,
or a graph change, including an unrelated commit.

### Deployment revisions

Resource Manager and `cloudshell template apply` request a live observation
after commit, including commits with errors. Reopen the container app
deployment page or use `cloudshell resource show application.container-app:orders`
to check again. After a rollback, **Desired revision** can show the failed
digest while **Serving revision** shows the previous digest and **Ready**
says Yes. Readiness describes the public HTTP probe. Check the diagnostics
and compare both revisions before treating the rollout as successful.

`IResourceDeploymentRevisionProvider` supplies evidence for the authorized
resource. The Docker provider resolves the desired image and runtime revision ID from the graph and inspects
running, resource-owned local replicas. For staged ingress it follows the
active slot set, checks runtime revision labels and requires a successful
HTTP probe with the matching route marker. Single replicas must publish the probed port. The serving ID comes from the running container label when available. Use digests for immutable identification. Tags can move.

Missing or conflicting evidence leaves the serving revision unknown. Probe
timeouts report Ready No. Unsupported hosts, demand scaling, ordinary
multi-replica ingress and missing checks leave readiness unknown. Providers
without an observer return no row. Observations are snapshots, carry no
credentials or container configuration and create no deployment history.
Launchers can request the same observation without changing templates.

### Scoped template deployment

Use **Resource Manager → Templates → Import group** at
`/resources/templates`. Choose YAML or JSON, paste the document and select
**Apply template**. Import uses the selected destination's schema and the
default create-or-update mode. The UI read-only option still blocks apply.
Creating a group is a separate operation. The same [CLI example](cli.md#apply-resource-templates)
works in the editor. A denied submission leaves the draft available for correction.

Select a CloudShell destination and specify an existing group in
`metadata["resourceGroup.id"]`. Omitting the group targets ungrouped
resources. A template cannot select a different destination. When environment
admission is configured, an explicit `environmentId` must match that destination.

The Control Plane checks every definition before planning and again before
graph commit. The named group must exist and allow `resource-groups.read`.
Creation requires `resources.create` in the destination group. Updates require
`resources.manage` in both the current and requested scopes. An unregistered
graph target also requires ungrouped management. Use the explicit resource ID
when the stored ID differs from the type and name. External startup dependencies
require read or management access. Embedded workload grants require management
of the target and any referenced source identity resource.

A denied batch returns HTTP 403 before graph changes. A hidden registration
cannot be claimed as a new resource. These checks cover Resource Manager,
the CLI, launchers and SDKs using `IResourceTemplateManager`. Runtime
reconciliation, registration and identity provisioning follow graph commit.
They do not form one transaction. Check diagnostics and workload readiness
separately after an accepted apply.

#### Verifying scoped deployments

Build the solution first. The CLI test runs the built executable against
a loopback Control Plane with scoped test credentials. The browser test
requires Docker and Playwright Chromium and signs into the split shell
through Keycloak.

```bash
dotnet test CloudShell.Sample.Tests --filter FullyQualifiedName~CliAppliesRetriesAndUpdatesOnlyInTheAuthorizedGroup
dotnet test CloudShell.Sample.Tests -p:BrowserTests=true --filter FullyQualifiedName~ResourceManagerDeploysOnlyInTheAdmittedGroup
```

Both exercise the container app provider with a recording runtime. They
verify the accepted image and delivery of the updated digest to the runtime.
The browser test changes the group scope with the editor open. The CLI test
reapplies the same document and checks that one registration remains.

#### Live Docker verification

With Docker running, build the solution and run the live CLI check.

```bash
dotnet test CloudShell.Sample.Tests --filter FullyQualifiedName~CliPullsColdDigestsAndServesHealthyRevisions
```

This uses a temporary registry (`registry:2`) on the Docker daemon's loopback
interface with host networking. The fixture publishes two unique versions of
an `nginx:alpine` container and removes the local images before rollout.
It targets an existing, stopped, single-replica Orders app with a Docker
host, local HTTP endpoint and health probe. The CLI submits a digest using
`template apply --mode update-existing` to an authenticated Control Plane.

The test verifies a successful manifest GET in registry logs, the running
replica's exact image reference, version-specific HTTP content and a healthy
Control Plane probe. Reapplying the same image keeps the replica ID. A denied
group move leaves the first version serving and the second digest absent.
The authorized update must serve the second version. These checks are
external observations. A successful apply alone does not establish readiness.

Run the Resource Manager check with Playwright Chromium installed.

```bash
dotnet test CloudShell.Sample.Tests -p:BrowserTests=true --filter FullyQualifiedName~ResourceManagerPullsColdDigestsAndServesHealthyRevisions
```

This signs into the split shell through Keycloak and submits two image
digests through **Templates → Import group**. It checks the registry,
running replica and HTTP response after each rollout. Removing the caller's
group scope between updates must prevent the pull while the original version
continues to serve. Restoring access allows the update. The test refreshes
**Health** and checks the Orders app's status.

Run the CLI [staged replacement](orchestration-and-deployments.md#staged-docker-replacements)
check with Docker and `traefik:v3.0`.

```bash
dotnet test CloudShell.Sample.Tests --filter FullyQualifiedName~CliSwitchesTrafficAndRollsBackUnreadyReplicas
```

The test matches response hostnames to both running containers before
and after switching digests. It samples the public endpoint while a third
digest returns 503 on just replica two. It then deploys an image that
passes direct checks and returns 503 only through Traefik. The test
requires the previous route identifier, both previous backends and healthy
HTTP content to return automatically. Neither failure should leave any
candidate containers running.

Run the same two-replica checks through Resource Manager with Keycloak
and Playwright Chromium.

```bash
dotnet test CloudShell.Sample.Tests -p:BrowserTests=true --filter FullyQualifiedName~ResourceManagerSwitchesTrafficAndRollsBackUnreadyReplicas
```

The browser submits each digest through the template editor, checks
the committed-with-errors message for both failed rollouts and refreshes
the Health page after automatic recovery. The CLI reports those failures
with exit code 1. Both tests verify actual traffic independently.

These scenarios target existing apps on a local daemon. Creation and
remote Docker contexts remain outside this coverage.

### Seeded Settings And Secrets

Configuration Store and Secrets Vault resources support create-only seed
attributes for development templates and launcher samples. YAML is the
preferred authoring shape:

```yaml
resources:
  - type: configuration.store
    name: settings
    providerId: configuration
    endpoint: http://localhost:5101
    seed:
      entries:
        - name: Sample--Message
          value: Hello from template

  - type: secrets.vault
    name: secrets
    providerId: secrets-vault
    endpoint: http://localhost:6101
    seed:
      secrets:
        - name: Sample--ApiKey
          value: local-development-secret
          version: v1
```

Those values are accepted only when the resource is created. After the create
commit succeeds, the provider materializes them into runtime-owned state and
the accepted graph state omits the seed attributes. Applying the same
attributes to an existing Configuration Store or Secrets Vault is rejected, and
default resource-template export does not emit seeded settings or secret values.
Future import/export work should add permission-protected flows for moving
runtime-owned settings and secrets, including versioning semantics.

The implemented apply surfaces are:

- `IResourceTemplateManager.ApplyResourceTemplateAsync(...)` for in-process
  and remote Control Plane clients.
- `POST /resource-templates/apply` on the Control Plane API.
- `GET /resource-definition-schemas` on the Control Plane API, which projects
  the installed code-first class, type, and capability schemas needed to map
  authored template paths back to canonical attribute IDs.
- `CloudShell.Cli template apply`, which accepts `create-or-update`,
  `create-only`, and `update-existing` apply modes.
- `CloudShell.Cli run`, which discovers `cloudshell.yaml`, launches the
  same-version bundled local development host in the foreground, applies the
  template, and owns the host lifetime until Ctrl+C.
- launcher packages under `Launchers/`, including
  `Launchers/CSharp/CloudShell.AppHost.Launcher`, which builds a
  `ResourceTemplate` from a `ResourceGraphBuilder`, writes YAML or JSON, and
  applies it through the CLI or runs a local host profile before applying.

The CLI reads the target Control Plane's schema catalog before deserializing a
template. This keeps provider implementations in the Control Plane while still
making authored paths such as `environmentVariables` resolve predictably to
the provider-versioned canonical attribute ID used by validation and runtime
handlers.

Control Plane application setup also exposes `DefineResources(...)` and
`DefineInitialTemplate(...)` for in-memory graph declarations. Both callbacks
use `ControlPlaneResourceGraphBuilder`, register Resource Manager declarations
for the graph resources, and seed the in-memory Resource Model graph. Use
`DefineResources(...)` for ordinary programmatic host declarations. Use
`DefineInitialTemplate(...)` when the host wants to name the graph as a
template and attach environment or metadata while using the same builder
surface.

## Export And Portability

Exporting resources produces a resource template containing
`ResourceDefinition` entries. Export should prefer the graph-owned resource
state that can be reviewed, moved, edited, and applied again. It should not
dump provider runtime caches, live container IDs, logs, health snapshots,
secret values, or internal orchestrator deployment records.

Provider-owned configuration that is part of the resource contract should
appear as resource attributes, or as provider-owned configuration fields when
attributes are not the right shape. A capability may define and validate the
attribute contract, but resource-owned values should still live under
`attributes`. Secret material must not be exported. References to
configuration settings or secrets can be exported when they are non-secret
intent.

The Control Plane export result includes the resource type definitions used by
the exported entries so remote clients and split-hosted Resource Manager UIs
can serialize the same authored paths as the Control Plane instead of falling
back to raw or dotted attribute groups.

## Relationship To Orchestration

Resource templates are desired resource state. Orchestrator deployments are
internal runtime materialization records derived from accepted resource state.

The boundary is:

```text
Desired state
(ResourceTemplate)
    |
    v
Resource Graph
    |
    v
Resource Providers
    |
    v
Deployment Planning
    |
    v
Orchestrator
    |
    v
Running System
```

Do not wrap normal resource templates in `ResourceDeploymentDefinition` or any
deployment-shaped user authoring envelope. If an internal orchestration API
needs a deployment definition, it should use an orchestration-specific
contract such as `ResourceOrchestratorDeploymentDefinition` and it should be
produced by Resource Manager or a provider-owned planner after resource
definitions have been accepted.

## Provider Contract

The old provider-specific template engine is being replaced by graph-backed
resource definitions. Providers should move template support toward these
responsibilities:

- define the resource type, attributes, capabilities, operations, and value
  shapes they accept
- validate a proposed `ResourceDefinition`
- normalize provider-owned defaults into accepted graph state
- render accepted graph state back to `ResourceDefinition`
- plan runtime deployment changes when accepted resource state affects the
  running system

Resource Manager should no longer need provider-specific serializer and
deserializer logic for each resource type just to export or import a resource.
The resource definition shape is the serialization boundary; provider logic is
validation, normalization, and runtime planning.

Export responses should include the schema facets needed to serialize the
returned `ResourceTemplate`: resource class definitions, resource type
definitions, and capability attribute schemas. Remote clients use those schema
facets to rebuild `ResourceTemplateSerializerOptions` for import/export
round-tripping. They do not receive provider implementations; validation,
apply, projection, and runtime behavior remain installed in the Control Plane
through provider packages.

For generated launcher builders, the same schema facets should become the
generator input. Providers keep the source schema in code by registering
runtime `ResourceClassDefinition`, `ResourceTypeDefinition`, and capability
attribute definitions, then expose those through the catalog. Builder
generators should consume the catalog projection or a generated YAML/JSON
artifact derived from it, emit fluent APIs that write canonical attribute IDs,
and present stable authored names from schema `Path` metadata.

## Commands And Delete

Templates are not the only way to operate resources.

- Start, stop, pause, restart, and provider-specific operations remain resource
  commands.
- A provider may also treat an accepted resource-state change as implying a
  runtime transition, but the direct command surface remains available for
  operational actions.
- Delete remains a Resource Manager delete operation. It is not modeled as a
  user-authored deployment template.

## Migration Notes

Near-term migration work should:

- keep graph-backed ResourceTemplate import/export focused on
  `ResourceDefinition` entries
- keep the old provider-specific template serializer path deleted instead of
  reintroducing compatibility wrappers
- avoid preserving `ResourceDeploymentDefinition` compatibility wrappers unless
  an internal orchestration API still explicitly needs an orchestration-shaped
  DTO
- document non-parity for old provider templates while samples finish
  switching to the graph path

### UI import drafts

The template import editor tracks unsaved YAML/JSON edits through the shell's
navigation guard. The warning identifies the template document without exposing
its contents. Exporting another resource scope preserves an edited import draft;
an untouched importer can still be populated from the export. Clear explicitly
discards the draft, while a committed apply establishes the new saved baseline.
Failed applies retain the document and its pending-change state. Editing and
clearing are disabled while a template operation is running.

Export feedback distinguishes complete exports from warnings and incomplete
results. Error diagnostics retain the export preview for inspection but do not
copy that partial document into the importer. Error and warning toasts require
attention instead of reporting unqualified success; the diagnostics identify
which resources need investigation.

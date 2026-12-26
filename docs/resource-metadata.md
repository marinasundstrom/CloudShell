# Resource tags and system labels

CloudShell separates user-authored organizational tags from system-owned labels.
Neither replaces resource identity, registration, placement, or authorization.
Tags and labels are public resource metadata: do not put credentials or secret
values in either surface.

## Ownership and model

Users can enter standalone tags such as `production` or use the optional
`key: value` convention, for example `team: payments`. The first colon separates
the key from its value; later colons remain in the value. Pills omit the colon
for standalone tags.

`Resource.Tags` is an optional normalized key/value map. Standalone tags use an
empty value, so the existing API/template map supports both forms without a
second metadata model (for example, `{ "production": "", "team": "payments" }`).
`ResourceTags.Parse` and `FromTags` apply the convention. Keys are unique within
a resource, so editing `team` replaces its value rather than creating duplicate
team labels. `Resource.ResourceTags` returns an
empty map when absent. Keys are case-insensitive, limited to 128 ASCII letters,
digits, dots, slashes, underscores and hyphens; values are strings up to 256
characters without control characters. Empty values are allowed. A resource can
have at most 64 tags. The `cloudshell.` and `cloudshell/` prefixes are reserved.
`ResourceTags.Validate` returns a defensive read-only copy.

`Resource.SystemLabels` and `Resource.ResourceSystemLabels` expose read-only
labels. The Control Plane derives `cloudshell.resource.id`, `.name`, `.type`,
`.provider`, `.group`, `.owner` and `.parent` from the corresponding resource and
registration properties, when present. A label changes through its owning domain
operation, never by editing the label. Providers may project additional labels
under their own namespace, for example `example.test/role`; they must not impersonate
another provider. The Control Plane overwrites reserved CloudShell labels.

There is no tag inheritance from parents or resource groups. Empty tag maps clear
resource-specific tags. Omitted maps preserve existing tags when applying a
definition. Tags are not a tenant boundary and must not grant permissions.

## Authoring and persistence

Both programmatic `IResourceBuilder.WithTags` and resource-definition builders'
`WithTags` support the same validation. For example:

```csharp
resources.AddConfigurationStore("settings")
    .WithTags("production", "team: payments", "cost-center: 0012");
```

Resource definitions carry a top-level `tags` map in YAML and JSON. Template
export overlays current registration tags; import validates tags before applying
resources and persists supplied maps with the registration. System labels are
not exported as editable template fields: the destination derives them again.
Ambiguous YAML strings are quoted so values such as `0012` remain strings.
Graph state and resource records preserve tags through serialization.

Persistent registration tags use `ResourceRegistrations.TagsJson`. Transient
programmatic declarations retain changes for that host lifetime. `Persist()`
seeds declaration tags on initial registration; existing persisted tags remain
unless declaration overwrite is explicitly enabled. Tags are removed with their
registration. No tag history or optimistic-concurrency version is implemented;
saving replaces the entire tag map.

## API and extension parity

`IResourceManager.SetResourceTagsAsync(SetResourceTagsCommand)` owns tag editing.
The authorized registration store enforces `resources.manage`; UI components
use the manager rather than accessing persistence. The HTTP projection is
`PUT /api/control-plane/v1/registrations/{resourceId}/tags` (under the configured Control Plane
route prefix), with `{ "tags": { "team": "payments" } }`. Resource and
registration responses include tags; resource responses also include system
labels. Creation commands and requests accept optional tags. The remote client
preserves these fields and emits a resource-change notification after updates.

`ResourceQuery` supports state, provider, type, class, group and parent filters,
plus `Filter`. Text filters support resource names/kinds and tag text (including `team:payments`), `tag:key`,
`tag:key=value` or `tag:key:value`, `system:key`, and `system:key=value`. Matching is case-insensitive.
The HTTP list endpoint accepts equivalent query parameters; the remote client
forwards them. Tag and system selectors are distinct.

Future providers, launchers and language SDKs should carry the explicit `tags`
map unchanged and use the domain update operation. They must not encode tags as
provider configuration or silently grant access based on a tag. UI extensions
can use `ResourceTagEditor`; creation drafts opt into `IResourceTagDraft` so tags
participate in [circuit-scoped drafts](hosting-model.md#registration-drafts) and the common wizard review step.

## UI

The shared resource header displays up to three tag pills in one row beside
the Tags and labels control. Longer values truncate in the preview. A count
shows how many additional tags are available.
Narrow headers show the count on the tag button. Expanding the panel shows
the full set of pills and hides any duplicate pills in the header. The panel
uses the shared detail width limit and stacks label keys above their values
when space is limited.
The control reveals tag editing and an expandable, read-only system label list
with copy actions without displacing dashboard widgets by default. Registered
and declared resources with manage permission can edit tags unless the
workspace is read-only. Read-only mode still allows inspecting and copying labels.
After a successful save, the header and inventory show the committed tags
together. A pending inventory read cannot overwrite them. Resource list rows
display the same pills in the expanded list, and include tags in compact-row
hover hints to preserve density; search supports
tag and system-label selectors. The filter button reveals state, type, provider
and resource-group controls, indicates active filters, and sizes to its contents. It stacks the controls
on narrow screens. Lists can be grouped by resource type or resource group, or
shown as the resource hierarchy. Expanded and compact lists share this state.
The common wizard review step includes tag editing, and provider template
previews include the selected tags.

## Environment and container discovery

`ResourceEnvironmentScope` contains stable instance and environment IDs.
Configure `CloudShell:InstanceId` and `CloudShell:EnvironmentId` for a standing
host. The local default instance ID hashes the content-root path; the environment
ID defaults to the host environment name. A moved installation should retain
explicit IDs. These IDs describe ownership scope, not security isolation.

The Control Plane exposes `cloudshell.instance.id` and
`cloudshell.environment.id`. Resource-targeted container `run` and `create`
commands add these labels plus resource ID, and graph-available name/type/group
metadata, through the common Docker/Podman/Apple container adapter boundary.
Existing runtime owner labels continue to drive ownership checks. Custom runtimes
that bypass this boundary must implement equivalent metadata themselves.

Container discovery labels are descriptive metadata, not host-native groups or
security boundaries. Every resource-targeted creation command carries
`cloudshell.managed=true` and `cloudshell.resource.id`, even if no environment
scope was registered. `cloudshell.resource.name` is the addressable resource name;
`cloudshell.resource.display-name` is a separate optional presentation label.
The resource type and optional `cloudshell.resource.group` come from the graph.
Container app replicas additionally carry `cloudshell.container.role=replica`
and a one-based `cloudshell.container.replica`; their ingress carries role
`ingress`. SQL Server, RabbitMQ, and built-in web-service backing containers
carry role `backing-service`. Providers must explicitly identify roles rather
than deriving them from container names. Unknown/custom roles are not guessed.

For Docker CLI discovery:

```sh
docker ps -a --filter label=cloudshell.managed=true
docker ps -a --filter label=cloudshell.instance.id=team-host --filter label=cloudshell.environment.id=production
docker ps -a --filter label=cloudshell.resource.name=orders
docker ps -a --filter label=cloudshell.container.role=ingress
docker inspect --format '{{json .Config.Labels}}' CONTAINER
```

Labels appear on newly created containers; existing containers keep their original
metadata until normal recreation. CloudShell does not restart workloads merely
to update discovery metadata. Native grouping can be used by a provider when it
has real lifecycle meaning, but is not required for a container-host adapter.

Native Compose projects or Podman pods are not fabricated for visual grouping.
Use instance plus environment as the primary discovery scope and resource group
as secondary metadata. Implicit container apps now generate readable names as described in
[Container apps](resources/container-apps.md#container-names-and-adoption). They
discover and adopt existing name families before lifecycle operations, preserving
existing names. Other providers retain their current names; their migration remains
separate. Labels alone do not provide safe cross-host reconciliation. User tags are not automatically copied to container
labels, and editing tags does not recreate running containers.

## Shared tag colors

Pills receive a deterministic color from the full normalized tag (key and value),
including tags added through templates and APIs. A fixed palette provides paired
light/dark foreground colors and tinted backgrounds; arbitrary CSS is not accepted.
Users with `control-plane.configure` can select an existing pill while editing tags,
choose a color, and explicitly save the shared color. This is an environment-wide
presentation change, saved independently of resource creation or tag edits.
Automatic removes the override. Other UI sessions refresh their palette within
30 seconds while their resource views refresh.

`IResourceTagColorManager` owns these preferences in the Control Plane. GET/PUT
`/api/control-plane/v1/tag-colors` and the remote client provide split-host parity.
The editor queries `CanConfigureAsync` through GET
`/api/control-plane/v1/tag-colors/can-configure`. An older destination
without the route leaves shared colors read-only. Signed-in callers can
still read the palette. The destination checks writes independently.
PUT accepts `{ "tag": "team: payments", "color": "purple" }`; null color resets it.
The Control Plane stores overrides atomically in `Data/resource-tag-colors.json`
under its configured data directory. They survive host restarts and are shared
across users, rather than stored in individual browser preferences. Resource
exports carry tag data but not environment color overrides; imports use the
destination's shared override or deterministic default. Back up the shared color
settings with other environment settings. Multi-process writers to one data
directory are not supported.

Saving resource tags, creating a resource, or going back from wizard review
validates and commits pending tag input. Invalid or duplicate tags keep the editor
open with an error so input is not silently discarded.

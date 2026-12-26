# Proposals

Proposals are working documents for actionable product increments. They should
track the work that can plausibly be implemented in the current MVP, the next
post-MVP milestone, or a clearly scoped stabilization slice. Far-future ideas
belong in [Future directions](../future/) until they have a near-term
implementation path. Current behavior belongs in the
[Feature and specification index](../features.md) and the linked feature docs.

When a proposal changes direction or an implementation slice completes, update
the relevant proposal together with [Roadmap](../roadmap.md),
[ADR](../../ADR.md), and [Changelog](../../CHANGELOG.md). Durable decisions
belong in ADR; landed implementation changes belong in the changelog. The
repo-local Codex skills also require this synchronization for feature and
stabilization work.

Use the [Refactoring tracker](../refactoring.md) for active cross-cutting
cleanup task lists. Proposals should retain feature shape, value, open
questions, and remaining work; the tracker should carry current refactoring
slices, completed cleanup, and near-term boundary work. Landed behavior should
move into the relevant specification docs, not remain as the main content of a
proposal. When a proposal contains current implementation details, verify the
details against code before moving them. If feature/specification docs were
written from the start, link to those docs from the proposal and keep only the
active proposal work here. Review proposal Mermaid diagrams during the same
pass: move valid current diagrams to feature/spec docs, update stale diagrams
before moving them, and leave proposal diagrams only when they explain active
design work or deferred options.

## Proposal Status

The [team environments queue](../roadmap.md#team-environments) takes priority
for new features. Keep Launcher compatibility visible throughout this work.

Active architecture increment: [Tenant environments](core/tenant-environments.md)
is partially implemented. Each environment has its own Control Plane; the
validated catalog, configured membership and destination-bound clients are available.
Fresh combined hosts can enable [verified tenant signup](../installation.md#self-service-tenant-signup)
using email or [OpenID Connect](../installation.md#signup-with-openid-connect).
[Authorized shell routes](../hosting-model.md#environment-bound-shell-routes) bind scoped managers. [Reconnects](../hosting-model.md#routed-circuit-reconnects) recheck admission. [Provider isolation](../hosting-model.md#routed-provider-views) and [unsaved work protection](../hosting-model.md#unsaved-navigation-protection) are in place. [Environment selection](../hosting-model.md#environment-selection) checks destination admission before switching. Host-scoped [environment customization](../environment-customization.md)
is available through C# builders and configuration; tenant theme inheritance and
branding administration remain planned.

This table is the authoritative active proposal catalog. Keep it current
whenever proposal status, MVP relevance, fit, or remaining work changes.
Execution order is owned by the active queue in [Roadmap](../roadmap.md);
proposal index numbers below are for stable reference, not permission to pull
work ahead of the roadmap. Milestone scope remains authoritative in
[Roadmap](../roadmap.md).

Active proposals should start with a short metadata block before deeper design
detail:

```markdown
## Status

- Status: In progress | Proposed | Migration in progress | Partially implemented
- Strategy fit: High | Medium | Low, with one short reason
- Canonical feature docs: links to implemented/current behavior
- Remaining action: the next concrete work or decision
- Out of scope: deferred or future-direction items
```

Avoid using `Status` to restate the whole implementation history. If the
proposal needs that context, link to the feature/spec docs or changelog and
keep only the delta that affects remaining work.

| Index | Proposal | Status | Fit likelihood | Action |
| --- | --- | --- | --- | --- |
| 1 | [Platform foundations](core/platform-foundations.md) | In progress | High; this is the MVP convergence lens. | Continue action for UI consistency, sample confidence, diagnostics, persisted-state handoff, and release hardening. Move landed foundations into specs as they settle. |
| 2 | [Secrets management](services/secrets-management.md) | In progress | High; required for app settings and secrets integrations. | Continue focused Resource Manager assignment polish, safe reference display, diagnostics, and identity-backed access. |
| 3 | [Identity and access](core/identity-and-access.md) | Current implementation working document | High; required for built-in and external identity validation. | Keep only remaining identity/access work here. Move stable auth, permissions, grants, and sample behavior into specification docs. |
| 4 | [Lifecycle orchestration](core/lifecycle-orchestration.md) | Proposed | High; directly improves Resource Manager operations and traceability. | Take after current action-capability and diagnostics stabilization, starting with common procedure/event semantics. |
| 5 | [Logging infrastructure](core/logging-infrastructure.md) | In progress | High; supports MVP traceability and diagnostics. | Continue audit schema, retention, metrics/traces alignment, and diagnostic display work; keep provider log metadata already landed in specs. |
| 6 | [Resource monitoring](core/resource-monitoring.md) | In progress | High; supports provider diagnostics and app-centric Resource Manager pages. | Use [Resource Monitoring and Usage](../monitoring-and-usage.md) as the landed spec. Continue provider coverage, live updates, and history decisions here. |
| 7 | [Resource recovery](core/resource-recovery.md) | Proposed | Medium-high; valuable after lifecycle and liveness foundations are stable. | Defer implementation until lifecycle procedure, health/liveness, and provider restart semantics are clearer. |
| 8 | [Service telemetry and degradation](core/service-observability-and-degradation.md) | Proposed | Medium-high; valuable for local degradation analysis but easy to overbuild. | Take only slices that improve app-centric diagnosis with existing logs, traces, metrics, health, and monitoring. |
| 9 | [Container applications](containers/container-applications.md) | In progress | High; core MVP proof. | Continue orchestration convergence, deployment/revision clarity, route rebinding, storage/identity/networking integration, and user-facing diagnostics. |
| 10 | [Container host abstraction](containers/container-host-abstraction.md) | In progress | High; required for default/local and future host targets. | Continue credential readiness diagnostics and provider-owned runtime infrastructure without blocking the local/default host path. |
| 11 | [Virtual network resource](networking/virtual-network-resource.md) | In progress | High; required network primitive. | Continue UI-managed exposure, provider diagnostics, and service/name-mapping integration. |
| 12 | [Load balancer resource](networking/load-balancer-resource.md) | In progress | High; required for explicit public routing and replicated app scenarios. | Continue provider selection, validation, host readiness, lifecycle, and public endpoint UX. |
| 13 | [DNS and name mapping](networking/dns-and-name-mapping-resource.md) | In progress | High for MVP naming; provider-backed DNS is later. | Finish name-mapping update/delete UI and local hostname diagnostics; defer provider-backed DNS propagation until network providers are stronger. |
| 14 | [Storage and volume mappings](storage/volume-mappings.md) | In progress | High; required for stateful local apps. | Continue provider-backed materialization, host/storage compatibility diagnostics, relationship visibility, and usage integration. |
| 15 | [Deployment artifacts](core/deployment-artifacts.md) | Proposed | High; required for create/edit UI that works when the Control Plane and workload host are remote. | Wire the first application resource provider and Resource Manager create/edit section to the landed resource-scoped artifact upload API before broad app create/edit UX. |
| 16 | [Remote Docker hosts](containers/remote-docker-hosts.md) | Partially implemented | Medium; useful but should not block local/default host MVP. | Keep behind shared host abstraction. Take concrete slices only when they validate the host boundary or unblock samples. |
| 17 | [Provider-created and runtime-managed resources](core/provider-created-and-runtime-managed-resources.md) | In progress | High; supports replica/resource diagnostics and cleanup. | Use [Provider-created and runtime-managed resources](../runtime-managed-resources.md) as the landed spec. Continue provider-observed IDs, health, placement, ownership traversal, and materialization diagnostics. |
| 18 | [Orchestrator deployments and environment revisions](deployment/deployments-and-revisions.md) | In progress | High for container app internals; later for public rollout history. | Finish controller/reconciliation boundary for first start, routing rebinding, service tear-down, and cleanup. Keep rich rollout history deferred. |
| 19 | [CoreShell platform boundary](core/coreshell-platform.md) | Proposed | Medium-high; keeps common shell infrastructure reusable while CloudShell remains a Control Plane product shell. | Use the CoreShell Fluent UI sample as the reference app and extract only proven common shell building blocks from CloudShell Hosting. |
| 20 | [UI composition library](core/ui-composition.md) | Current implementation working document | Medium-high; active only where it stabilizes current UI surfaces. | Avoid broadening for MVP. Use it to reduce current shell, Settings, and Resource Manager drift; keep generic library behavior in [UI composition](../ui-composition.md). |
| 21 | [Shell notifications and toasts](core/shell-notifications.md) | Partially implemented | Medium-high; supports Azure-like operation feedback and strengthens CoreShell as a common shell layer. | Continue through the CoreShell platform boundary: keep generic behavior in the CoreShell Fluent UI sample and adapt CloudShell to Control Plane-backed producers. |
| 22 | [Resource graph and runtime separation](core/resource-graph-and-runtime-separation.md) | Migration in progress; active migration anchor | High; foundational to templates, graph apply, and orchestration. | Continue ResourceDefinition-based templates, graph-backed provider migration, and retirement of obsolete provider-template paths. |
| 23 | [Cross-language local development](core/cross-language-local-development.md) | In progress | High; required to keep CloudShell ecosystem-neutral. | Harden the installed CLI, project-local YAML, and same-version foreground development-host MVP, then align launcher/profile and SDK work with that boundary. |
| 24 | [Managed SQL Server resource](resources/managed-sql-server.md) | Partially implemented | Medium-high; valuable after MVP storage, identity, and database access stabilize. | Keep current SQL Server local-development bridge stable. Defer full managed database surface until provider-backed grants, storage, and backup/restore value are clear. |
| 25 | [Intent-first resource authoring](core/intent-first-resource-authoring.md) | Proposed | Medium-high; broadens authoring without making CloudShell code-centric. | Start AI operations work with deployment diagnosis in proposal 29. Use validated draft review for authoring once provider diagnostics and review/apply are ready. |
| 26 | [Device registration and management](iot/device-registration-and-management.md) | Proposed | Medium-high; extends the existing Device Registry through one provider-neutral inventory and onboarding model. | Start with operator-initiated registration, stable external identifier bindings, and later enrollment reconciliation into the same device record. Keep update, deployment, and flashing execution deferred. |
| 27 | [Operations workspace and customizable dashboards](core/operations-workspace.md) | Core implemented; follow-up | High; gives developers and operators a compact overview with persistent resource navigation. | Use the operations workspace spec for current behavior; validate provider coverage, large graphs, and multi-instance shared preferences. |
| 28 | [Development tunnels](networking/development-tunnels.md) | Partially implemented | High; supports remote local-development access and explicit resource discovery. | Strengthen relay health and complete dedicated UI and non-C# launcher parity; use the feature specification for implemented behavior. |
| 29 | [Running apps as a team](core/team-environments.md) | Partially implemented | High, current product priority | Preview CloudShell deployments and show the serving revision after recovery. Continue with interactive terminals and AI diagnosis. |

## Deferred Strategy Notes

These items fit CloudShell's long-term direction, but they are not active
proposals. Pull one back into `docs/proposals/` only when there is a clear
incremental implementation slice with near-term value.

| Direction | Fit likelihood | Next action |
| --- | --- | --- |
| [Deployment projection](../future/deployment-projection.md) | High long-term fit for portability and target-specific deployment output. | Defer until ResourceDefinition apply, container app orchestration, networking, storage, identity, and on-premise target boundaries are stable. |
| [CloudShell agents and clustering](../future/agents-and-clustering.md) | High long-term fit for scaling CloudShell-managed services and host-local execution across machines, regions, and data-center-like boundaries. | Keep MVP relevance limited to agent/reconciliation-shaped execution boundaries. Defer remote agents, placement, regions, clustering, and multi-host replicas until local MVP and first on-premise hosting needs justify a slice. |
| [Resource graph import and code generation](../future/resource-graph-import-and-code-generation.md) | High adoption fit for Docker Compose and existing local app topologies. | Defer implementation; revisit after container apps, volumes, networking, and import/read-only UX are stable. |
| [Shell composition](../future/shell-composition.md) | High strategic fit for the post-MVP extensible shell platform. | Use [CoreShell platform boundary](core/coreshell-platform.md) for active extraction slices; keep this future note for deferred persistence, marketplace, and user-personalization ideas. |
| [Resource Manager project structure](../future/resource-manager-project-structure.md) | Medium-high structural fit once Resource Manager UI and CoreShell boundaries are proven. | Defer physical project/assembly restructuring until current UI and shell composition paths are stable. |
| [Broader IoT device provisioning and management](../future/iot-device-provisioning.md) | Plausible later fit for edge/device environments. | Use the active [device registration and management proposal](iot/device-registration-and-management.md) for the scoped registration increment. Keep firmware/OS updates, application deployment, flashing, and broader fleet management deferred. |

## Feature Doc Migration Queue

Completed work should move from proposals into feature/specification docs, or
be linked from proposals when the feature/specification docs already contain
the implementation details. Some areas are large enough to process as their
own documentation slice instead of folding into this overview cleanup.

| Area | Current source | Feature doc target | Action |
| --- | --- | --- | --- |
| Container apps | [Container applications](containers/container-applications.md) current implementation section and changelog entries | [Container Apps](../resources/container-apps.md), [Application resources](../resources/application-resources.md), [Resource model](../resource-model.md), and [Networking](../networking.md) | Initial drain done for Resource Manager, deployment, replica, monitoring, ingress, relationship, and readiness behavior. Later pass should verify all changelog details are represented and remove any remaining landed detail from the proposal. |
| SQL Server | [Managed SQL Server resource](resources/managed-sql-server.md) current implementation section and changelog entries | [SQL Server resources](../resources/sql-server.md), [Application resources](../resources/application-resources.md), and [Resource identity and permissions](../resource-identity-and-permissions.md) | Initial drain done for builder, database child-resource, grant reconciliation, storage, and local container-backed bridge behavior. Later pass should verify sample-specific behavior and provider caveats. |
| Identity and access | [Identity and access](core/identity-and-access.md) | [Resource identity and permissions](../resource-identity-and-permissions.md) and [Authentication and authorization](../authentication-and-authorization.md) | Initial cleanup done; later pass should verify all Keycloak and protected-service details are represented in feature docs. |
| Resource monitoring and usage | [Resource monitoring](core/resource-monitoring.md) | [Resource Monitoring and Usage](../monitoring-and-usage.md), [Persistence](../persistence.md), and [Control Plane API](../control-plane-api.md) | Initial spec extracted. Later pass should verify provider-specific resource docs link to the spec. |
| Orchestrator deployments and environment revisions | [Orchestrator deployments and environment revisions](deployment/deployments-and-revisions.md) | [Orchestration and Deployments](../orchestration-and-deployments.md), [Container Apps](../resources/container-apps.md), and [Resource templates](../resource-templates.md) | Initial spec extracted for internal deployment records, environment revisions, replica groups, API/client read model, and authoring boundary. Later pass should drain remaining implemented controller/reconciliation detail from the proposal. |
| Observability and logging | [Logging infrastructure](core/logging-infrastructure.md), [Service telemetry and degradation](core/service-observability-and-degradation.md), and changelog entries | [Observability](../observability.md), [Resource Monitoring and Usage](../monitoring-and-usage.md), [Control Plane API](../control-plane-api.md), and [Persistence](../persistence.md) | Initial spec extracted for signal taxonomy, log-source contracts, resource events, traces, metrics, monitoring, usage, health, routes, permissions, and boundaries. Later pass should drain structured logging, UI filtering, retention, and correlation details. |
| Container hosts | [Container host abstraction](containers/container-host-abstraction.md), [Remote Docker hosts](containers/remote-docker-hosts.md), and changelog entries | [Container Hosts](../resources/container-hosts.md), [Container Apps](../resources/container-apps.md), [Programmatic resources](../programmatic-resources.md), and [Orchestration and Deployments](../orchestration-and-deployments.md) | Initial spec extracted for generic host resource shape, descriptors, resolver order, capabilities, diagnostics, runtime boundaries, and provider/launcher parity. Later pass should drain Docker-specific host details as remote host support stabilizes. |
| Storage and volumes | [Storage and volume mappings](storage/volume-mappings.md) and changelog entries | [Storage and Volumes](../resources/storage-and-volumes.md), [Container Hosts](../resources/container-hosts.md), [Application resources](../resources/application-resources.md), and [SQL Server resources](../resources/sql-server.md) | Initial spec extracted for storage/volume resource types, volume-consumer payloads, permissions, materialization observations, Resource Manager views, diagnostics, and provider/launcher parity. Later pass should drain provider-backed storage and usage details as they land. |
| Provider-created and runtime-managed resources | [Provider-created and runtime-managed resources](core/provider-created-and-runtime-managed-resources.md) and changelog entries | [Provider-created and runtime-managed resources](../runtime-managed-resources.md), [Resource model](../resource-model.md), [Container Apps](../resources/container-apps.md), and [Orchestration and Deployments](../orchestration-and-deployments.md) | Initial spec extracted for source, management mode, visibility, ownership, cleanup behavior, Resource Manager filtering, API/client projection, container app runtime replicas, storage-owned hidden volumes, and provider/launcher parity. Later pass should drain provider-created durable-resource examples as they land. |
| Cross-language local development | [Cross-language local development](core/cross-language-local-development.md) and changelog entries | [Launchers](../launchers-and-app-hosts.md), [CloudShell CLI](../cli.md), [SDK clients](../sdk-clients.md), and language resource docs | Initial drain done for C# launcher, TypeScript/JavaScript, Java launcher, CLI `--data-dir`, SDK-client, and sample behavior. Later pass should verify package status and generated-client guidance. |
| Resource model providers | [Resource graph and runtime separation](core/resource-graph-and-runtime-separation.md) provider sections and diagrams | [Resource model providers](../resource-model-providers.md), [ResourceDefinition structure](../resource-definition-structure.md), and [Extensions](../extensions.md) | Initial spec extracted for type providers, class/type definitions, capability and operation providers, graph validators, apply providers, projection providers, provider package shape, and parity expectations. Proposal diagrams that still mention generated wrappers or persistence strategies are now marked proposal-only. |
| UI/CoreShell composition | [CoreShell platform boundary](core/coreshell-platform.md), [UI composition library](core/ui-composition.md), [Shell composition](../future/shell-composition.md), and changelog entries | [Architecture](../architecture.md), [UI composition](../ui-composition.md), [Shell customization](../shell-customization.md), and extension docs | Initial proposal cleanup done; current package split and CloudShell/CoreShell consumption now live in feature docs. Later pass should verify landed CoreShell services, Blazor adapter, route/link resolution, Settings, navigation, notifications, and reference-sample behavior against code and changelog entries. |

## Current execution alignment

Use [Roadmap](../roadmap.md) for the active MVP queue and concrete execution
plan. Proposal work should be pulled only when it improves that queue:
supported sample confidence, the app-centric Resource Manager loop,
container-app runtime coherence, routing/name/readiness diagnostics, or
intentional documentation of accepted MVP bridges.

The active MVP queue maps to proposal areas this way:

1. **Classify exposed seams in supported samples** through
   [Platform foundations](core/platform-foundations.md),
   [Resource graph and runtime separation](core/resource-graph-and-runtime-separation.md),
   and the relevant resource/provider proposal for the exposed seam.
2. **Tie off Application Topology first** through
   [Container applications](containers/container-applications.md),
   [Storage and volume mappings](storage/volume-mappings.md),
   [Secrets management](services/secrets-management.md),
   [Identity and access](core/identity-and-access.md),
   [DNS and name mapping](networking/dns-and-name-mapping-resource.md), and
   [Load balancer resource](networking/load-balancer-resource.md).
3. **Make exposed container-app runtime behavior coherent** through
   [Container applications](containers/container-applications.md),
   [Orchestrator deployments and environment revisions](deployment/deployments-and-revisions.md),
   [Provider-created and runtime-managed resources](core/provider-created-and-runtime-managed-resources.md),
   and [Container host abstraction](containers/container-host-abstraction.md).
4. **Close routing, name, and readiness rough edges** through
   [Virtual network resource](networking/virtual-network-resource.md),
   [Load balancer resource](networking/load-balancer-resource.md),
   [DNS and name mapping](networking/dns-and-name-mapping-resource.md),
   [Container host abstraction](containers/container-host-abstraction.md), and
   resource-specific diagnostics proposals as needed.
5. **Smooth Resource Manager paths and document bridges** through
   [Platform foundations](core/platform-foundations.md), the relevant feature
   docs, and proposal cleanup where landed behavior has already moved into a
   specification.

The ordered backlog remains valid but should not displace the active queue:

- Configuration, secrets, and identity polish.
- Persisted-state handoff and launcher/profile data-root clarity.
- Storage and volume materialization diagnostics beyond the current local
  bridge.
- Identity validation beyond the built-in provider, keeping Keycloak smoke
  coverage green.
- Lifecycle traceability, audit, logging, monitoring, recovery, and degradation
  slices that directly improve app-centric diagnosis.
- Host and runtime foundation work, including remote Docker hosts, only when
  it validates the shared host abstraction or unblocks supported samples.
- Runtime-managed resource enrichment where container apps need observed IDs,
  health, placement, or materialization diagnostics.
- CoreShell, UI composition, notifications, deployment artifacts,
  cross-language hardening, and intent-first authoring only where the roadmap
  active queue calls for them.

Agent/reconciliation work is a guardrail, not a separate active proposal:
shape host-local execution changes so they can later become typed
agent-side assignments with leases, desired/observed state, idempotency, and
diagnostics. Remote agents, placement, regions, clustering, and multi-host
replica scheduling remain future-direction work until the roadmap promotes a
near-term slice.

Use [Roadmap](../roadmap.md) for the reasoning behind this order and the
concrete MVP execution plan.

# Running apps as a team

## Status

- Status: Partially implemented
- Strategy fit: High. Teams need to deploy, operate and diagnose apps together.
- Canonical feature docs: [Hosting](../../hosting-model.md), [authorization](../../authentication-and-authorization.md), [container apps](../../resources/container-apps.md) and [deployments](../../orchestration-and-deployments.md).
- Remaining action: Preview changes and show desired and serving revisions in both clients.
- Out of scope: Shared multi-tenant Control Planes, cluster scheduling, host shells and autonomous changes.

## Environment admission follow-up

[Configured membership](../../authentication-and-authorization.md#tenant-membership-and-environment-admission)
and [scoped client access](../../hosting-model.md#destination-bound-clients)
are available. Follow [tenant environments](tenant-environments.md#identity-and-access)
and the [Keycloak check](../../authentication-and-authorization.md#live-keycloak-delegation)
for [authorized shell routes](../../hosting-model.md#environment-bound-shell-routes).
Use [routed providers](../../hosting-model.md#routed-provider-views) and
[guarded navigation](../../hosting-model.md#unsaved-navigation-protection).
[Environment selection](../../hosting-model.md#environment-selection) retires the old binding.
[Session revocation](../../authentication-and-authorization.md#delegated-session-revocation)
covers independent tabs and log streams. [Destination role changes](../../authentication-and-authorization.md#destination-role-changes)
apply while the browser ticket remains valid. Extend the checks to individual
grants and privileged operations as administration becomes available.

## Access administration

[My access](../../authentication-and-authorization.md#effective-resource-access)
explains the signed-in caller's grants.
[Scoped inspection](../../authentication-and-authorization.md#scoped-principal-inspection)
provides a directory snapshot for one exact principal on a readable resource.
[Access auditing](../../authentication-and-authorization.md#access-auditing)
covers inspections, permission commands and role mapping reloads. [Operator access](../../authentication-and-authorization.md#operator-access)
covers individual registered resources and [resource groups](../../authentication-and-authorization.md#group-operator-access).
[Assignment review](../../authentication-and-authorization.md#operator-assignment-review)
covers missing targets, registration changes and confirmed identity removal.

Give administrators a way to inspect, grant and revoke access for users,
groups and automation identities. Show the source and scope of each grant.
Preserve [separate administration permissions](../../authentication-and-authorization.md#administration-boundaries)
when extending shell entry, environment access and scoped resource operations.
Keep [workload permissions](../../resource-identity-and-permissions.md) distinct
from the rights of people operating the app.

Prove that a viewer can inspect Orders, a pipeline can deploy only Orders,
and an operator can open its terminal only with an explicit grant. None can
grant themselves access or change host configuration. Compare Resource Manager,
direct API and remote client results before and after revocation. Record actor,
destination, target, operation and outcome for access changes and privileged use.

## Deploy directly from Resource Manager and the CLI

CloudShell is the primary target. A team with a running Control Plane and a
published image should be able to complete a deployment entirely in either
client. Neither path requires CI, a Launcher or a third-party deployment tool.

| Entry point | Existing starting point | Proposed complete workflow |
| --- | --- | --- |
| Resource Manager | [Scoped apply](../../resource-templates.md#scoped-template-deployment) uses destination schemas and permissions. | Select the environment, load or edit the template, review changes, deploy and follow readiness and history without leaving the UI. |
| [CLI](../../cli.md#apply-resource-templates) | Scoped create, retry, digest update and denial are verified against a running Control Plane. | Preview and deploy non-interactively, wait for readiness or query progress later, and return structured diagnostics and a meaningful exit status for scripts. |

### Shared deployment workflow

Keep target selection, template preparation, validation, apply and observation
usable independently. Both clients use the same domain operations and results
through the Control Plane. CloudShell accepts a [ResourceTemplate](../../resource-templates.md)
as desired state. Providers own workload execution. Future integrations can
produce templates or consume those operations without changing either client.
Defer adapters for other targets until a concrete target needs one.

1. **Review.** Start with an Orders template referencing a published image by
   digest and existing environment resources. Show the resolved destination,
   apply mode, proposed creates and updates, and validation diagnostics without
   mutating state. Keep registry credentials at the destination.
2. **Apply.** Use [destination authorization](../../resource-templates.md#scoped-template-deployment)
   for the reviewed plan. Detect changes between review and submission.
3. **Observe.** Build on [live Docker verification](../../resource-templates.md#live-docker-verification)
   and [staged Docker replacements](../../orchestration-and-deployments.md#staged-docker-replacements).
   Show which revision is serving and whether it is ready in both clients,
   including when rollback leaves the desired digest different from the serving one.
4. **Update.** Reapply unchanged, then change the digest and apply again.
   Verify the same app is updated without duplicate resources. Retain
   `UpdateResourceImageAsync` for focused image changes.

Run the full scenario once per client. Then create from the UI, update from
the CLI and inspect the same deployment history in both. Correlate each
request with the affected resources and observed readiness. Test a
successful rollout, an inaccessible image, a lost response followed by retry,
and a denied target. A retry must not create a duplicate rollout. Report which
version is serving after failure. Then prove the same workflow with a packaged
application using [deployment artifacts](deployment-artifacts.md). Resolve
artifact transfer, integrity checks and retention before accepting uploads.

## Integrated terminal

Use [Aspire's interactive terminal experience](https://aspire.dev/dashboard/terminals/)
as the interaction reference. Start with a temporary session on a selected
running container replica. Keep the environment, app and replica visible
alongside logs. Support keyboard input, resize, exit and explicit close.
Show why the action is unavailable for unsupported providers or images.

The Control Plane authorizes the session and the provider owns execution.
Treat interactive access as privileged because it can expose workload data.
Audit session metadata only. Exclude input and output from logs, AI context
and session history. End the session on revocation, timeout, environment
switch or replica replacement. Never silently attach to another replica.
Evaluate attachment to an opted-in interactive process separately.

## AI assistance

Start with “Why did the Orders deployment fail?” Use only authorized,
redacted deployment events, readiness diagnostics and selected log excerpts.
Link each conclusion to evidence and say when evidence is missing. Test a
denied Production resource, a secret in diagnostics and instructions embedded
in logs. Treat workload content as untrusted data. Clear context on switching
environments and decide model hosting, data egress and retention before
sending any context to an external model.

Next, offer a reviewable change through [intent-first resource authoring](intent-first-resource-authoring.md).
Show the target and diff, run normal provider validation and require explicit
user approval and fresh authorization at apply time. The assistant has no
independent deployment or terminal rights.

## Launcher checkpoint

For each changed contract, record whether Launchers can express the target,
use caller credentials, submit the same template and read the same diagnostics.
Mark UI-only features explicitly. After the UI and CLI proof, compare C#
and a non-C# Launcher against the same Test app, including a denied Production
attempt. Keep local launch and attach flows covered. Track gaps and owners in
[cross-language local development](cross-language-local-development.md).

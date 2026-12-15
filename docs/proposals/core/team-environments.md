# Running apps as a team

## Status

- Status: Proposed
- Strategy fit: High. Teams need to deploy, operate and diagnose apps together.
- Canonical feature docs: [Hosting](../../hosting-model.md), [authorization](../../authentication-and-authorization.md), [container apps](../../resources/container-apps.md) and [deployments](../../orchestration-and-deployments.md).
- Remaining action: Prove membership enforcement across a split WebUI and two Control Planes.
- Out of scope: Shared multi-tenant Control Planes, cluster scheduling, host shells and autonomous changes.

## First slice — admission to an environment

Follow [tenant environments](tenant-environments.md#identity-and-access).
Configure one tenant with Test and Production, each with its own Control Plane
and an app named Orders. Use a trusted issuer and subject for external users.
Start with administrator-configured membership and explicit environment grants.

1. Implement a scoped `IControlPlaneEnvironmentAccess` policy. Filter the
   catalog and check membership before acquiring a destination credential.
   A denied connection sends no outbound request.
2. Enforce admission at each destination independently. Preserve the caller's
   identity through split hosting. A shared WebUI credential alone cannot
   establish the user's rights. Apply resource checks after admission.
3. Extend `ControlPlaneEnvironmentConnectionFactoryTests` and remote contract
   tests with a Test-only user, a non-member and a revoked member. Exercise
   simultaneous callers, direct Production URLs, wrong-audience credentials
   and identical resource IDs. Check that denied requests reveal no inventory.
   Keep the single-environment local startup path covered.

Decide how the destination learns about revocation and how quickly existing
credentials and streams lose access. Resolve this before enabling switching.

## Access administration

Give administrators a way to inspect, grant and revoke access for users,
groups and automation identities. Show the source and scope of each grant.
Separate shell entry and administration from Control Plane administration,
environment access, resource-group scope and individual resource operations.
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
| Resource Manager | Import group accepts YAML or JSON through Apply template. | Select the environment, load or edit the template, review changes, deploy and follow readiness and history without leaving the UI. |
| [CLI](../../cli.md#apply-resource-templates) | `template apply` accepts a file, apply mode and remote `--control-plane` endpoint. | Preview and deploy non-interactively, wait for readiness or query progress later, and return structured diagnostics and a meaningful exit status for scripts. |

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
2. **Apply.** Select Test explicitly and submit the template through
   `ApplyResourceTemplateAsync`. Verify authorization for every affected
   resource, including creation in the target group. Reject attempts to
   modify unrelated resources. Keep validation and planning in the Control Plane.
3. **Observe.** Distinguish accepted desired state from a ready workload.
   Verify the provider pulls the image and the expected version serves traffic.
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

---
title: CloudShell 0.1.0-preview.6
description: See what changed in CloudShell Preview 6 and how to upgrade the CLI and your self-hosted environment.
---

# CloudShell 0.1.0-preview.6

For Preview 6, we refreshed the CloudShell UI and focused on stability in both the UI and the Control Plane.

[Install the CLI](get-started.md#1-install-the-preview-cli) with the .NET 11 SDK. The CLI and development host ship together on [NuGet.org](https://www.nuget.org/packages/CloudShell.Cli/0.1.0-preview.6).

## UI refresh

In the **Resources** workspace, select a resource to open its dashboard beside a compact version of the list. You can move directly from the frontend to the API it calls without going back to the inventory. The list stays in place while you inspect logs, traces and health checks.

Drag the divider to resize the list. Choose **Hide resources** to give the active view more room and **Show resources** to bring the list back. **Widen resource list** returns to the full inventory.

<figure class="cs-doc-shot">
  <a href="../images/showcase-workspace-frontend.png"><img src="../images/showcase-workspace-frontend.png" alt="Frontend highlighted in the compact list beside its running status, health checks, endpoint and relationship to the API"></a>
  <figcaption>The frontend dashboard is open. Select API in the left pane to inspect the service it calls.</figcaption>
</figure>

Resource panels show when data is loading, keep the last successful results visible during refresh and offer a retry when a request fails. The resource graph leaves more room for dependency labels.

## Control Plane stability

Reloading Resource Manager while dependencies start no longer disposes the services an action still needs. The Control Plane checks permissions before dispatch and keeps those services alive until the action finishes. Explicit cancellation still works.

## Try the refreshed workspace

- **Follow a failed request.** Open a trace and select a span to see which service failed and how the caller recovered. The [.NET application guide](resources/dotnet-apps.md) shows a real request and its fallback.
- **Inspect replicas.** Open the environment map to see a container app, its active revision and its replicas. Use the [application guide](resources/applications.md) to compare running a project with running its container image.
- **Inspect a dependency.** Open the resource graph and follow the link from an application to the store or broker it uses. [Compare the YAML and C# declarations](resource-templates.md) behind a dependency.
- **Share a local endpoint.** The [JavaScript container sample](https://github.com/marinasundstrom/CloudShell/tree/main/samples/JavaScriptContainerApp) supports optional Dev Tunnels. Start the frontend before configuring a tunnel. Access defaults to restricted.

## Before upgrading

Back up any persistent Control Plane database before starting the new host. Startup applies migrations for resource tags and runtime intent. Test on a copy first and retain the backup for rollback.

If you installed the global CLI from MyGet, update it from NuGet.org. You can leave the old feed out of new projects.

```bash
dotnet tool update --global CloudShell.Cli --version 0.1.0-preview.6 --source https://api.nuget.org/v3/index.json
cloudshell --help
```

Keep CloudShell package references at the same version. The bundled host pulls matching Configuration Store, Secrets Vault and Device Registry images from [GitHub Container Registry](https://github.com/marinasundstrom/CloudShell/pkgs/container/cloudshell). The published images target Linux on x86-64. An ARM host needs x86-64 emulation to run those images.

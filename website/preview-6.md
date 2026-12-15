---
title: CloudShell 0.1.0-preview.6
description: See what changed in CloudShell Preview 6 and how to upgrade the CLI and your self-hosted environment.
---

# CloudShell 0.1.0-preview.6

[Install the CLI](get-started.md#1-install-the-preview-cli) with the .NET 11 SDK. The CLI and development host ship together on [NuGet.org](https://www.nuget.org/packages/CloudShell.Cli/0.1.0-preview.6).

## Try these workflows

- **Follow a failed request.** Open a trace and select a span to see which service failed and how the caller recovered. The [.NET application guide](resources/dotnet-apps.md) shows a real request and its fallback.
- **Inspect replicas.** Open the environment map to see a container app, its active revision and its replicas. Use the [application guide](resources/applications.md) to compare running a project with running its container image.
- **Start a service with dependencies.** Reloading Resource Manager during startup keeps the in-flight action alive. The Control Plane still enforces permissions and explicit cancellation.
- **Share a local endpoint.** The [JavaScript container sample](https://github.com/marinasundstrom/CloudShell/tree/main/samples/JavaScriptContainerApp) supports optional Dev Tunnels. Start the frontend before configuring a tunnel. Access defaults to restricted.

## Before upgrading

Back up any persistent Control Plane database before starting the new host. Startup applies migrations for resource tags and runtime intent. Test on a copy first and retain the backup for rollback.

If you installed the global CLI from MyGet, update it from NuGet.org. You can leave the old feed out of new projects.

```bash
dotnet tool update --global CloudShell.Cli --version 0.1.0-preview.6 --source https://api.nuget.org/v3/index.json
cloudshell --help
```

Keep CloudShell package references at the same version. The bundled host pulls matching Configuration Store, Secrets Vault and Device Registry images from [GitHub Container Registry](https://github.com/marinasundstrom/CloudShell/pkgs/container/cloudshell). The published images target Linux on x86-64. An ARM host needs x86-64 emulation to run those images.

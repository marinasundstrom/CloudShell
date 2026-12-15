---
title: Get started with the CloudShell CLI
description: Install the CloudShell preview CLI, describe a local application environment in YAML, and open Resource Manager.
---

# Get started with the CloudShell CLI

CloudShell is currently available as a **preview**. The supported first-run path is the `cloudshell` .NET tool with a project-local `cloudshell.yaml` file. Expect packages, commands, and resource shapes to evolve while the project is in preview.

## Prerequisites

- The [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)
- Docker for container-backed resources and built-in services
- Node.js and npm for the JavaScript example

## 1. Install the preview CLI

Install [CloudShell CLI 0.1.0-preview.6](https://www.nuget.org/packages/CloudShell.Cli/0.1.0-preview.6) from NuGet.org. The tool includes the local development host.

```bash
dotnet tool install --global CloudShell.Cli --version 0.1.0-preview.6
cloudshell --help
```

Already using CloudShell? Read the [Preview 6 release notes and upgrade steps](preview-6.md#before-upgrading) before starting a new host against an existing database.

## 2. Add `cloudshell.yaml`

Save this template alongside an `app` folder containing a Node.js project with an `npm run dev` script that listens on port 5173. Starting from an empty folder? [Build the example app](tutorials/first-app.md#1-create-the-application).

```yaml
name: hello-cloudshell
environment: local

resources:
  - type: application.javascript-app
    name: api
    displayName: Sample API
    project:
      path: ./app
    runtime: node
    packageManager: npm
    script: dev
    endpoints:
      - name: http
        protocol: http
        host: localhost
        port: 5173
        targetPort: 5173
        exposure: Local
```

Paths are relative to the folder containing the YAML file. Keep secrets out of source-controlled templates; use a Secrets Vault resource for secret values.

## 3. Run the environment

From the folder containing `cloudshell.yaml`, run:

```bash
cloudshell run
```

The CLI starts the bundled local development host, applies the resource template, and prints the Resource Manager URL. The host stays attached to the terminal; press <kbd>Ctrl</kbd>+<kbd>C</kbd> to stop it.

## 4. Operate it in Resource Manager

Open the printed URL to:

- check resource state and health;
- start or stop supported resources;
- open application and management endpoints;
- follow dependencies in the resource graph; and
- inspect logs, traces, metrics, monitoring, and activity when the resource exposes those signals.

## Next steps

- Explore [Resources on desktop, tablet and phone](workspace.md) and choose a display density.
- Follow [Build your first CloudShell app](tutorials/first-app.md) for a complete JavaScript walkthrough.
- Learn the [core concepts](concepts.md).
- Understand [development and shared hosting](development-and-hosting.md).
- Learn how [resource templates](resource-templates.md) and [launchers](launchers.md) author the same graph.
- Browse the [resource catalog](resources/index.md).
- See how [telemetry and observability](observability.md) fit together.
- Try the complete [`samples/YamlAppHost`](https://github.com/marinasundstrom/CloudShell/tree/main/samples/YamlAppHost) example.

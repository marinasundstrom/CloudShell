# CloudShell

[![NuGet preview](https://img.shields.io/nuget/vpre/CloudShell.Cli?label=NuGet)](https://www.nuget.org/packages/CloudShell.Cli/)
[![CloudShell docs](https://img.shields.io/badge/docs-CloudShell-1769e0)](https://marinasundstrom.github.io/CloudShell/)

> **Disclaimer:** Project is in an early phase. This is not a committed product.

CloudShell combines infrastructure as code (IaC) with a self-hosted portal for
distributed applications. Declare resources and dependencies in YAML or use
a launcher in C#, TypeScript, JavaScript, Java, Go or Python. Resource Manager
shows the running services, their health and the requests between them.

It is for developers building local distributed apps, platform teams building
self-hosted internal cloud tooling, and extension authors adding resource
types, providers, UI, diagnostics, or service integrations. CloudShell gives
those users one shared resource graph across code, Resource Manager, the CLI,
and the Control Plane API instead of binding the platform to one programming
language or one public cloud.

The CloudShell UI is a Fluent UI shell built on CoreShell, the generic shell
contribution model for pages, navigation, sections, settings, and extension
surfaces. Resource Manager is the first major CloudShell extension in that
shell, with an operational experience inspired by the .NET Aspire Dashboard.

**Resources view:**

<a href="images/resources.png"><img src="images/resources.png" style="max-height: 300px" alt="Resources view" /></a>

**Graphs (from UI):**

<p align="center">
  <a href="images/resource-graph.png"><img src="images/resource-graph.png" width="45%" alt="Resource graph" /></a>
  &nbsp;
  <a href="images/runtime-graph.png"><img src="images/runtime-graph.png" width="45%" alt="Runtime graph" /></a>
</p>

## Package Channels

Install [CloudShell 0.1.0-preview.6](https://www.nuget.org/packages/CloudShell.Cli/0.1.0-preview.6)
from NuGet.org with the .NET 11 SDK. Use the same version for the CLI and
any CloudShell packages you reference. The standard NuGet.org source is sufficient.

The main package entry points are:

| Package | Use |
| --- | --- |
| `CloudShell.Cli` | Install the `cloudshell` .NET tool and matching YAML development host. |
| `CloudShell.ResourceModel` | Author and serialize portable resource definitions and templates. |
| `CloudShell.AppHost.Launcher` | Build a C# launcher/AppHost that targets the standard development host. |
| `CloudShell.AppHost` | Compose a custom CloudShell Control Plane and Resource Manager host. |
| `CloudShell.Configuration.Client` | Read settings from a CloudShell Configuration Store. |
| `CloudShell.Secrets.Client` | Read secrets from a CloudShell Secrets Vault. |
| `CloudShell.DeviceRegistry.Client` | Enroll and operate clients against a CloudShell Device Registry. |

Prerelease versions must be selected explicitly when adding a package, for
example `dotnet add package CloudShell.AppHost --version 0.1.0-preview.6`.

## Team server setup

For a new team server, run `dotnet CloudShell.Host.dll --setup` from the
published host directory. The [installation guide](docs/installation.md)
covers the local browser wizard, first administrator, optional tenant and
developer CLI sign-in. Local development with `cloudshell run` needs no setup.

## Getting Started

The first CloudShell MVP experience uses the installed CLI, a project-local
`cloudshell.yaml`, and the default development host bundled with the tool at
the same version.

Install the CLI from NuGet.org:

```bash
dotnet tool install --global CloudShell.Cli --version 0.1.0-preview.6
```

From a project directory containing `cloudshell.yaml`, run:

```bash
cloudshell run
```

CloudShell starts in the foreground, applies the YAML resource template, and
prints the Resource Manager URL. Host output remains in that terminal until
you press Ctrl+C. This MVP command does not use a daemon.

The installed CLI host runs Configuration Store, Secrets Vault, and Device
Registry resources from matching versioned images in
`ghcr.io/marinasundstrom/cloudshell`. Docker pulls an image when the selected
resource is first started. Contributors running the host from this repository
continue to use the service projects as local processes by default. See
[Built-in service runtime](docs/built-in-service-runtime.md) for the mode
switch, local image build, and local registry workflow.

To build and publish the three services to a development registry on
`localhost:5000`:

```bash
eng/containers/publish-built-in-services-local.sh local
```

The command prints the three host configuration overrides needed to run a
container-backed development host against that local registry.

Try the complete ASP.NET Core example in
[`samples/YamlAppHost`](samples/YamlAppHost):

```bash
cd samples/YamlAppHost
cloudshell run
```

Open the printed CloudShell URL, then start **YAML Sample API** in Resource
Manager and open <http://localhost:5265>.

## Integration Paths

| Path | Status |
| --- | --- |
| YAML app host through `cloudshell run` | Primary MVP path; foreground host lifecycle implemented. |
| C# launchers and resource builders | Most complete authoring path today. |
| JavaScript/TypeScript launchers | Active work; experimental until default run behavior, packaging, and samples are stable. |
| Java launchers | Active work; experimental until default run behavior, packaging, and samples are stable. |
| Go launchers | Experimental initial ResourceTemplate builder and local host launcher sample. |
| Python launchers | Experimental ResourceTemplate builder and local host launcher sample. |
| Control Plane API and remote client | Available for automation, split hosting, and integrations. |
| Runtime service clients | Configuration, secrets, and SQL client paths exist for workloads that consume CloudShell-managed services. |

## Ways To Use CloudShell

| Mode | Use when | Status |
| --- | --- | --- |
| Resource Manager UI | You want to inspect resources, follow relationships, run actions, and diagnose local environments visually. | Implemented; first major shell experience. |
| Launcher | You are developing an app and want the CloudShell graph to live with that project. | C# most complete; JavaScript/TypeScript, Java, Go, and Python experimental. |
| CLI | You want to run `cloudshell.yaml` with the bundled development host, or need automation and resource operations. | Foreground YAML MVP implemented; see [CloudShell CLI](docs/cli.md). |
| Daemon hosting | You want a persistent local CloudShell instance installed on the machine for tools, scripts, users, or launchers to attach to. | Implemented for local Control Plane process reuse. |
| Custom or split host | You are building an internal platform, provider package, UI extension, or self-hosted environment. | Supported architecture; still stabilizing. |

## Application Providers

CloudShell includes built-in application providers for the local-development
resource graph. These are not meant to be a complete deployment platform yet;
they are the current supported resource types for modeling and running
application workloads through Resource Manager, launchers, and the Control
Plane API.

| Application type | Resource type | Status |
| --- | --- | --- |
| .NET app | `application.dotnet-app` | Implemented; most complete project-backed app path. |
| JavaScript/TypeScript app | `application.javascript-app` | Implemented for Node.js/package-manager local apps; framework-specific helpers are future work. |
| Java/JVM app | `application.java-app` | Implemented for local JVM processes and samples; Java service-client and launcher support remain experimental. |
| Go app | `application.go-app` | Implemented for local Go services through the C# provider model; Go launcher support is experimental. |
| Python app | `application.python-app` | Implemented for local Python services with C# and Python launcher authoring; Python launcher support is experimental. |
| Executable application | `application.executable` | Implemented for generic host-local commands, workers, tools, and emulators. |
| Container app | `application.container-app` | Implemented for local container workloads; Docker is the first runtime target and orchestration diagnostics are still hardening. |
| SQL Server | `application.sql-server` and `application.sql-database` | Implemented for local SQL Server in a container with volumes and database children; reusable non-local SQL support is future work. |
| RabbitMQ | `application.rabbitmq` | Implemented for local RabbitMQ in a container with AMQP and management endpoints; specialized broker management UI is future work. |

## Current Capabilities

- Resource Manager web UI with resource inventory, relationships, actions,
  endpoints, diagnostics, logs, traces, metrics, monitoring, and activity.
- ResourceDefinition-backed graph declarations through code, templates, CLI,
  API, and launcher workflows.
- Built-in providers for local applications, containers, SQL Server, RabbitMQ,
  configuration, secrets, storage, networking, DNS/name mappings, load
  balancing, identity, logs, traces, and usage.
- Resource-scoped authorization, configurable authentication, and EF Core
  persistence with SQLite or SQL Server.
- CoreShell-backed extension points for shell pages, navigation, settings, and
  sections, plus CloudShell-specific extension points for resource providers,
  Resource Manager UI, diagnostics, runtime adapters, and client helpers.

## Core Concepts

### CloudShell Environments

A CloudShell environment is the managed cloud-like environment for a local,
team-owned, or on-premise deployment. It is made up of a Control Plane,
installed capability packages, resource state, and one or more UI hosts.

### Host Applications

A CloudShell host application is the ASP.NET Core app that composes one
deployment. It can host the CloudShell UI, the Control Plane, or both. In local
development, a combined host can run programmatically declared resources
through the same local Control Plane that manages them.

### Capability Packages

CloudShell capability packages add environment capabilities. They can
contribute Control Plane resource providers, resource type definitions,
programmatic declaration helpers, Resource Manager UI support, shell views, and
client helpers. The intended distribution model is NuGet packages that expose
CloudShell extension registrations for host applications to install.

### Resources

Resources represent things CloudShell can manage, such as applications,
containers, databases, networks, storage, identities, configuration services,
and infrastructure components.

See [CloudShell Terminology](docs/terminology.md) for canonical vocabulary and
[Resource model](docs/resource-model.md) for the projected object model,
endpoint mappings, and ownership rules.

### Resource Providers

Providers connect CloudShell resources to underlying implementations such as
local processes, Docker, networking systems, or external platforms.

CloudShell provider authoring is currently C#-only. Workloads written in other
languages integrate through resource declarations, templates, launchers, or
Resource Manager/Control Plane clients that target the same resource model.

### Resource Groups

Resource groups organize related resources into project boundaries for
management, filtering, and authorization.

CloudShell uses the same resource model through code, the Resource Manager UI,
and the Control Plane API.

## Example

CloudShell resources can be declared from code and then run through the same
Control Plane model:

```csharp
resources
    .AddDotnetProject(...)
    .AddContainerApplication(...)
    .AddVirtualNetwork(...);
```

Applications, infrastructure, networking, and operational capabilities are
represented through the same resource graph. For full launcher examples, see
`samples/CSharpAppHost`, `samples/TypeScriptAppHost`, `samples/JavaAppHost`,
`samples/GoAppHost`, and `samples/PythonAppHost`.

## Projects

- `CloudShell.Hosting`: Razor class library for the Blazor shell, layout, static assets, built-in Resource Manager, Extensions, and Observability views.
- `CoreShell`: framework-neutral shell contribution model for pages, menus, targets, sections, and shell services.
- `CoreShell.Blazor`: Blazor adapter for CoreShell content and section projection.
- `CloudShell.AppHost`: combined-host composition helpers that wire the CloudShell UI and Control Plane into one ASP.NET Core process.
- `Launchers/`: language-specific app-host launcher packages that emit ResourceTemplates and ask the CLI or Control Plane API to apply them.
- `CloudShell.Host`: development sample host that wires CloudShell UI, Control Plane, and local provider extensions together.
- `CloudShell.LocalDevelopmentHost`: stable local Control Plane and UI host profile with the built-in provider presets for launcher-based samples.
- `CloudShell.Cli`: installable .NET tool that carries the same-version default development host and runs YAML app hosts in the foreground.
- `CloudShell.ControlPlane`: control-plane services, authorization adapters, resource/log stores, and the versioned OpenAPI endpoint module.
- `CloudShell.Abstractions`: extension SDK, shell contributions, and resource contracts.
- `CloudShell.Client`: shared SDK client credential primitives.
- `CloudShell.ControlPlane.Client`: remote domain client for the Control Plane API.
- `CloudShell.Configuration.Client`: SDK client and `IConfiguration` integration for Configuration Store service APIs.
- `CloudShell.Configuration`: service-discovery configuration helpers.
- `CloudShell.ConfigurationService`: standalone ASP.NET Core configuration service application.
- `CloudShell.Secrets.Client`: SDK client and `IConfiguration` integration for Secrets Vault service APIs.
- `CloudShell.Persistence`: EF Core SQLite or SQL Server persistence for resources and local Identity.
- `CloudShell.ResourceModel`: Resource model and ResourceDefinition graph contracts.
- `CloudShell.ControlPlane.ResourceModel`: Control Plane Resource Manager integration for graph-backed Resource model state.
- `CloudShell.ControlPlane.Providers`: built-in Resource model providers and their Control Plane/runtime adapter integrations.
- `CloudShell.ControlPlane.Providers.UI`: Resource Manager UI integration for built-in Resource model providers.
- `CloudShell.Abstractions.Tests`: extension registration and validation tests.

## Contributing

See the project workflow and tracking docs:

- [Development workflow](CONTRIBUTIONS.md): how to make changes in focused,
  verified slices.
- [Changelog](CHANGELOG.md): dated implementation, stabilization, sample, and
  documentation history.
- [Architecture decision log](ADR.md): durable product and architecture
  decisions.

## Prerequisites

- .NET 11 SDK.
- Docker Desktop or a local Docker daemon if you want to use the Docker sample.

The repository includes `global.json` to select the latest installed patch of the .NET 11.0.1xx SDK. CI and release checks use 11.0.101.

## Run

From the repository root:

```bash
dotnet restore
dotnet run --project CloudShell.Host --urls http://localhost:5088
```

Then open:

```text
http://localhost:5088
```

Useful routes:

- `/resources`: resource inventory and resource groups.
- `/resources/add`: add a resource by choosing a registered resource type.
- `/resources/templates`: export and import resource group templates.
- `/resources/docker-engine`: Docker Engine detail view.
- `/extensions`: installed extensions and contributed resource types.
- `/api/control-plane/v1`: versioned Control Plane API.
- `<configuration-service-endpoint>/api/configuration/settings?resourceId=...`: token-authenticated configuration service API.
- `/openapi/control-plane-v1.json`: OpenAPI document for generated clients.

Local-development host and launcher samples are also available:

- `samples/YamlAppHost`: declares an ASP.NET Core app, Configuration Store, Secrets Vault, and Device Registry in `cloudshell.yaml` and runs them with the installed `cloudshell` tool.
- `CloudShell.LocalDevelopmentHost`: reusable Control Plane/UI host profile used by launcher-based samples.
- `samples/CSharpAppHost`: declares a JavaScript app and Configuration Store resource from a C# launcher app, then applies the template through the CLI.
- `samples/TypeScriptAppHost`: declares the same style of graph from TypeScript using the experimental `@cloudshell/local-development` package.
- `samples/JavaScriptApp`: declares a Node.js app resource from a C# launcher and runs it as a local process managed by CloudShell.
- `samples/JavaApp`: declares a Java app resource from a C# launcher and runs it as a local JVM process managed by CloudShell.
- `samples/JavaAppHost`: declares a Java app, Configuration Store, and Secrets Vault from a Java launcher source file, then applies the template through the CLI.
- `samples/GoAppHost`: declares a Go app, Configuration Store, and Secrets Vault from a Go launcher program, then applies the template through the CLI.
- `samples/PythonAppHost`: declares a Python app, Configuration Store, and Secrets Vault from a Python launcher script, then applies the template through the CLI.
- `samples/JavaScriptContainerApp`: wraps a JavaScript app as a Dockerfile-backed container app with replica scaling.
- `samples/RoboticMowerIoT`: declares a robotic mower IoT app from a C# launcher, with a React frontend, a SignalR container backend, Device Registry enrollment, and a simulated mower device.
- `samples/CoreShell.FluentUiSample`: reference CoreShell-only Fluent UI shell with a sample extension module; use it as the testbed for common shell building blocks before CloudShell-specific integration.
- `samples/CloudShell.UiExtensionHost`: hosts only the CloudShell UI and a custom UI extension.
- `samples/CloudShell.ResourceHost`: hosts CloudShell UI and Control Plane together with a sample resource provider.
- `samples/ProjectReference`: declares two .NET app resources from a C# launcher where one references the other in an Aspire-style dev loop.

## Test

```bash
dotnet build
dotnet test CloudShell.Abstractions.Tests/CloudShell.Abstractions.Tests.csproj --no-restore
```

## Documentation

- [CloudShell goal](docs/goal.md)
- [Why CloudShell](docs/why-cloudshell.md)
- [CloudShell and Aspire](docs/cloudshell-and-aspire.md)
- [Domain model](docs/domain-model.md)
- [Launchers and app hosts](docs/launchers-and-app-hosts.md)
- [CloudShell Terminology](docs/terminology.md)
- [System design guidelines](docs/system-design-guidelines.md)
- [Roadmap](docs/roadmap.md)
- [Architecture decision log](ADR.md)
- [Changelog](CHANGELOG.md)
- [Control plane API and generated clients](docs/control-plane-api.md)
- [Authentication and authorization](docs/authentication-and-authorization.md)
- [Hosting model](docs/hosting-model.md)
- [Localization](docs/localization.md)
- [Persistence](docs/persistence.md)
- [Programmatic resources](docs/programmatic-resources.md)
- [Resource templates](docs/resource-templates.md)
- [Built-in resource types](docs/resources/resource-types.md)
- [Application resources](docs/resources/application-resources.md)
- [Python applications](docs/resources/python-applications.md)
- [Configuration services](docs/configuration-services.md)
- [Executable applications](docs/resources/executable-applications.md)

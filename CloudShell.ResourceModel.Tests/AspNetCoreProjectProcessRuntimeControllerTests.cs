using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.IO.Compression;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using Microsoft.Extensions.Configuration;
using ResourceGraphState = CloudShell.ResourceModel.ResourceState;

namespace CloudShell.ResourceModel.Tests;

public sealed class AspNetCoreProjectProcessRuntimeControllerTests
{
    [Theory]
    [InlineData(true, "dotnet watch 🔥 Hot reload enabled. For a list of supported edits, see the documentation.", "Information")]
    [InlineData(true, "dotnet watch 💡 Press Ctrl+R to restart.", "Information")]
    [InlineData(true, "dotnet watch ❌ Build failed.", "Error")]
    [InlineData(true, "Unhandled exception during startup.", "Error")]
    [InlineData(false, "dotnet watch 🔥 Hot reload enabled.", "Error")]
    public void StandardError_OnlyTreatsWatchStartupHintsAsInformation(bool watching, string message, string expected)
    {
        Assert.Equal(expected, AspNetCoreProjectProcessRuntimeController.GetStandardErrorSeverity(watching, message));
    }

    [Fact]
    public void CommandFactory_CreatesRunCommandFromGraphAttributes()
    {
        var projectPath = CreateFullPath("repo", "src", "Api", "Api.csproj");
        var projectDirectory = Path.GetDirectoryName(projectPath)!;
        var resource = CreateResource(
            "src/Api/Api.csproj",
            arguments: "--urls http://localhost:5229",
            hotReload: false,
            useLaunchSettings: false);
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateStartInfo(resource, projectPath);

        Assert.Equal("dotnet", command.FileName);
        Assert.Equal(
            ["run", "--project", projectPath, "--no-build", "--no-launch-profile", "--", "--urls", "http://localhost:5229"],
            command.ArgumentList.ToArray());
        Assert.Equal(projectDirectory, command.WorkingDirectory);
        Assert.False(command.UseShellExecute);
        Assert.True(command.RedirectStandardOutput);
        Assert.True(command.RedirectStandardError);
        Assert.Equal(resource.EffectiveResourceId, command.Environment[AspNetCoreProjectEnvironmentNames.ResourceId]);
        Assert.Equal(resource.Name, command.Environment[AspNetCoreProjectEnvironmentNames.ResourceName]);
    }

    [Fact]
    public void CommandFactory_CreatesWatchCommandWhenHotReloadIsEnabled()
    {
        var resource = CreateResource(
            "src/Api/Api.csproj",
            hotReload: true,
            useLaunchSettings: false);
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateStartInfo(resource, "/repo/src/Api/Api.csproj");

        Assert.Equal(
            ["watch", "--non-interactive", "--project", "/repo/src/Api/Api.csproj", "run", "--no-launch-profile"],
            command.ArgumentList.ToArray());
        Assert.Equal(
            "true",
            command.Environment[AspNetCoreProjectEnvironmentNames.DotNetWatchRestartOnRudeEdit]);
    }

    [Fact]
    public void CommandFactory_CreatesUrlsArgumentFromEndpointRequests()
    {
        var resource = CreateResource(
            "src/Api/Api.csproj",
            hotReload: false,
            useLaunchSettings: false,
            endpointRequests:
            [
                new(
                    "http",
                    "http",
                    Host: "127.0.0.1",
                    Port: 5229,
                    Exposure: "Local")
            ]);
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateStartInfo(resource, "/repo/src/Api/Api.csproj");

        Assert.Equal(
            ["run", "--project", "/repo/src/Api/Api.csproj", "--no-build", "--no-launch-profile", "--", "--urls", "http://127.0.0.1:5229"],
            command.ArgumentList.ToArray());
    }

    [Fact]
    public void CommandFactory_PreservesProjectPathWithSpacesAsSingleArgument()
    {
        var projectPath = CreateFullPath("repo", "src", "My Api", "Api.csproj");
        var projectDirectory = Path.GetDirectoryName(projectPath)!;
        var resource = CreateResource(
            "src/My Api/Api.csproj",
            hotReload: false,
            useLaunchSettings: false);

        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateStartInfo(resource, projectPath);

        Assert.Equal(
            ["run", "--project", projectPath, "--no-build", "--no-launch-profile"],
            command.ArgumentList.ToArray());
        Assert.Equal(projectDirectory, command.WorkingDirectory);
    }

    [Fact]
    public void CommandFactory_AppliesGraphEnvironmentVariables()
    {
        var resource = CreateResource(
            "src/Api/Api.csproj",
            environmentVariables: new Dictionary<string, AspNetCoreProjectEnvironmentVariableValue>
            {
                ["CLOUDSHELL_TRACE_INGEST_ENDPOINT"] = new(
                    "http://localhost:5104/api/control-plane/v1/traces/ingest"),
                ["ApplicationTopology__SqlServer__ResourceName"] = new(
                    "graph-application-topology-sql-server"),
                ["EMPTY_VALUE"] = new()
            });
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateStartInfo(resource, "/repo/src/Api/Api.csproj");

        Assert.Equal(
            "http://localhost:5104/api/control-plane/v1/traces/ingest",
            command.Environment["CLOUDSHELL_TRACE_INGEST_ENDPOINT"]);
        Assert.Equal(
            "graph-application-topology-sql-server",
            command.Environment["ApplicationTopology__SqlServer__ResourceName"]);
        Assert.Equal(string.Empty, command.Environment["EMPTY_VALUE"]);
    }

    [Fact]
    public void CommandFactory_LetsGraphEnvironmentVariablesOverrideDerivedValues()
    {
        var resource = CreateResource(
            "src/Api/Api.csproj",
            environmentVariables: new Dictionary<string, AspNetCoreProjectEnvironmentVariableValue>
            {
                ["services__project-reference-api__http__0"] = new("http://127.0.0.1:6000")
            });
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateStartInfo(
                resource,
                "/repo/src/Api/Api.csproj",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["services__project-reference-api__http__0"] = "http://127.0.0.1:5229"
                });

        Assert.Equal(
            "http://127.0.0.1:6000",
            command.Environment["services__project-reference-api__http__0"]);
    }

    [Fact]
    public async Task EnvironmentReferenceResolver_ResolvesConfigurationAndSecretEnvironmentVariables()
    {
        var resource = CreateResource(
            "src/Api/Api.csproj",
            environmentVariables: new Dictionary<string, AspNetCoreProjectEnvironmentVariableValue>
            {
                ["SAMPLE_MESSAGE"] = new(
                    ConfigurationSettingRef: new(
                        "configuration.store:sample-app",
                        "Sample:Message")),
                ["SAMPLE_API_KEY"] = new(
                    SecretRef: new(
                        "secrets.vault:sample-app",
                        "sample-api-key")),
                ["LITERAL"] = new("literal")
            });
        var resolver = new AspNetCoreProjectEnvironmentReferenceResolver(
            [new FixedConfigurationSettingReferenceResolver()],
            [new FixedSecretReferenceResolver()]);

        var values = await resolver.ResolveAsync(resource);

        Assert.Equal("Hello from configuration", values["SAMPLE_MESSAGE"]);
        Assert.Equal("secret-value", values["SAMPLE_API_KEY"]);
        Assert.False(values.ContainsKey("LITERAL"));
    }

    [Fact]
    public async Task ServiceDiscoveryResolver_DerivesVariablesFromGraphReferences()
    {
        const string apiResourceId = "application.dotnet-app:graph-project-reference-api";
        var apiState = CreateState(
            "graph-project-reference-api",
            "src/Api/Api.csproj",
            resourceId: apiResourceId,
            endpointRequests:
            [
                new(
                    "http",
                    "http",
                    Host: "127.0.0.1",
                    Port: 5229,
                    Exposure: "Local")
            ],
            serviceDiscoveryName: "project-reference-api");
        var frontend = CreateResource(
            "src/Frontend/Frontend.csproj",
            name: "graph-project-reference-frontend",
            references:
            [
                ResourceReference.ReferenceResourceId(
                    apiResourceId,
                    typeId: AspNetCoreProjectResourceTypeProvider.ResourceTypeId)
            ]);
        var resolver = new AspNetCoreProjectServiceDiscoveryEnvironmentResolver(
            new ResourceGraphModel(new InMemoryResourceStateProvider([apiState])));

        var variables = await resolver.ResolveAsync(frontend);

        Assert.Equal(
            "http://127.0.0.1:5229",
            variables["services__project-reference-api__http__0"]);
        Assert.Equal(
            "http://127.0.0.1:5229",
            variables["services__graph-project-reference-api__http__0"]);
        Assert.Equal(
            "http://127.0.0.1:5229",
            variables["services__application.dotnet-app-graph-project-reference-api__http__0"]);
    }

    [Fact]
    public async Task ServiceDiscoveryResolver_DerivesVariablesFromReferencedGraphServiceEndpoints()
    {
        const string configurationResourceId = "configuration.store:graph-settings";
        const string secretsResourceId = "secrets.vault:graph-secrets";
        var configurationState = new ResourceGraphState(
            "graph-settings",
            ConfigurationStoreResourceTypeProvider.ResourceTypeId,
            ResourceId: configurationResourceId,
            Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            {
                [ConfigurationStoreResourceTypeProvider.Attributes.Endpoint] =
                    "http://127.0.0.1:5138"
            });
        var secretsState = new ResourceGraphState(
            "graph-secrets",
            SecretsVaultResourceTypeProvider.ResourceTypeId,
            ResourceId: secretsResourceId,
            Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            {
                [SecretsVaultResourceTypeProvider.Attributes.Endpoint] =
                    "http://127.0.0.1:6138"
            });
        var api = CreateResource(
            "src/Api/Api.csproj",
            references:
            [
                ResourceReference.ReferenceResourceId(
                    configurationResourceId,
                    typeId: ConfigurationStoreResourceTypeProvider.ResourceTypeId),
                ResourceReference.ReferenceResourceId(
                    secretsResourceId,
                    typeId: SecretsVaultResourceTypeProvider.ResourceTypeId)
            ]);
        var resolver = new AspNetCoreProjectServiceDiscoveryEnvironmentResolver(
            new ResourceGraphModel(new InMemoryResourceStateProvider(
            [
                configurationState,
                secretsState
            ])));

        var variables = await resolver.ResolveAsync(api);

        Assert.Equal(
            "http://127.0.0.1:5138",
            variables["services__graph-settings__settings__0"]);
        Assert.Equal(
            "http://127.0.0.1:5138",
            variables["services__configuration.store-graph-settings__settings__0"]);
        Assert.Equal(
            "graph-settings",
            variables["CLOUDSHELL_CONFIGURATION_SERVICE_NAME"]);
        Assert.Equal(
            configurationResourceId,
            variables["CLOUDSHELL_CONFIGURATION_GRAPH_SETTINGS_STORE_ID"]);
        Assert.Equal(
            "http://127.0.0.1:5138/api/configuration/stores/configuration.store%3Agraph-settings/settings",
            variables["CLOUDSHELL_CONFIGURATION_GRAPH_SETTINGS_ENDPOINT"]);
        Assert.Equal(
            "http://127.0.0.1:5138/api/configuration/stores/configuration.store%3Agraph-settings/settings",
            variables["CLOUDSHELL_CONFIGURATION_CONFIGURATION_STORE_GRAPH_SETTINGS_ENDPOINT"]);
        Assert.Equal(
            "http://127.0.0.1:6138",
            variables["services__graph-secrets__secrets__0"]);
        Assert.Equal(
            "http://127.0.0.1:6138",
            variables["services__secrets.vault-graph-secrets__secrets__0"]);
        Assert.Equal(
            "graph-secrets",
            variables["CLOUDSHELL_SECRETS_VAULT_NAME"]);
        Assert.Equal(
            secretsResourceId,
            variables["CLOUDSHELL_SECRETS_GRAPH_SECRETS_VAULT_ID"]);
        Assert.Equal(
            "http://127.0.0.1:6138/api/secrets/vaults/secrets.vault%3Agraph-secrets/secrets",
            variables["CLOUDSHELL_SECRETS_GRAPH_SECRETS_ENDPOINT"]);
        Assert.Equal(
            "http://127.0.0.1:6138/api/secrets/vaults/secrets.vault%3Agraph-secrets/secrets",
            variables["CLOUDSHELL_SECRETS_SECRETS_VAULT_GRAPH_SECRETS_ENDPOINT"]);
    }

    [Fact]
    public async Task ServiceDiscoveryResolver_DerivesVariablesFromReferencedSqlServerEndpointRequests()
    {
        const string sqlResourceId = "application.sql-server:application-topology-sql-server";
        var sqlState = new ResourceGraphState(
            "application-topology-sql-server",
            SqlServerResourceTypeProvider.ResourceTypeId,
            ResourceId: sqlResourceId,
            Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            {
                [SqlServerResourceTypeProvider.Attributes.EndpointRequests] =
                    ResourceAttributeValue.FromObject(new[]
                    {
                        new NetworkingEndpointRequestValue(
                            "tds",
                            "tcp",
                            TargetPort: 1433,
                            Host: "127.0.0.1",
                            Port: 14334,
                            Exposure: "Local")
                    })
            });
        var api = CreateResource(
            "src/Api/Api.csproj",
            references:
            [
                ResourceReference.ReferenceResourceId(
                    sqlResourceId,
                    typeId: SqlServerResourceTypeProvider.ResourceTypeId)
            ]);
        var resolver = new AspNetCoreProjectServiceDiscoveryEnvironmentResolver(
            new ResourceGraphModel(new InMemoryResourceStateProvider([sqlState])));

        var variables = await resolver.ResolveAsync(api);

        Assert.Equal(
            "127.0.0.1:14334",
            variables["services__application-topology-sql-server__tds__0"]);
        Assert.Equal(
            "127.0.0.1:14334",
            variables["services__application.sql-server-application-topology-sql-server__tcp__0"]);
    }

    [Fact]
    public async Task SqlServerCredentialEnvironmentResolver_DerivesCredentialEndpointFromReferencedSqlServer()
    {
        const string sqlResourceId = "application.sql-server:application-topology-sql-server";
        var sqlState = new ResourceGraphState(
            "application-topology-sql-server",
            SqlServerResourceTypeProvider.ResourceTypeId,
            ResourceId: sqlResourceId);
        var api = CreateResource(
            "src/Api/Api.csproj",
            references:
            [
                ResourceReference.ReferenceResourceId(
                    sqlResourceId,
                    typeId: SqlServerResourceTypeProvider.ResourceTypeId)
            ]);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CloudShell:PublicEndpoint"] = "http://localhost:5104"
            })
            .Build();
        var resolver = new AspNetCoreProjectSqlServerCredentialEnvironmentResolver(
            configuration,
            new ResourceGraphModel(new InMemoryResourceStateProvider([sqlState])));

        var variables = await resolver.ResolveAsync(api);

        Assert.Equal(
            "http://localhost:5104/api/sql-server/v1/credentials",
            variables["CLOUDSHELL_SQL_CREDENTIAL_ENDPOINT"]);
        Assert.Equal(
            "http://localhost:5104/api/sql-server/v1/credentials",
            variables["CLOUDSHELL_SQL_APPLICATION_TOPOLOGY_SQL_SERVER_CREDENTIAL_ENDPOINT"]);
        Assert.Equal(
            "http://localhost:5104/api/sql-server/v1/credentials",
            variables["CLOUDSHELL_SQL_APPLICATION_SQL_SERVER_APPLICATION_TOPOLOGY_SQL_SERVER_CREDENTIAL_ENDPOINT"]);
    }

    [Fact]
    public void CommandFactory_PrefersExplicitProjectArgumentsOverEndpointRequests()
    {
        var resource = CreateResource(
            "src/Api/Api.csproj",
            arguments: "--urls http://localhost:5010",
            hotReload: false,
            useLaunchSettings: false,
            endpointRequests:
            [
                new(
                    "http",
                    "http",
                    Host: "127.0.0.1",
                    Port: 5229,
                    Exposure: "Local")
            ]);
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateStartInfo(resource, "/repo/src/Api/Api.csproj");

        Assert.Equal(
            ["run", "--project", "/repo/src/Api/Api.csproj", "--no-build", "--no-launch-profile", "--", "--urls", "http://localhost:5010"],
            command.ArgumentList.ToArray());
    }

    [Fact]
    public void CommandFactory_CreatesPublishedOutputCommand()
    {
        var assemblyPath = CreateFullPath("repo", "publish", "Api.dll");
        var publishDirectory = Path.GetDirectoryName(assemblyPath)!;
        var resource = CreateResource(
            "src/Api/Api.csproj",
            arguments: "--urls http://localhost:5229",
            hotReload: true,
            useLaunchSettings: true);
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreatePublishedOutputStartInfo(resource, assemblyPath);

        Assert.Equal("dotnet", command.FileName);
        Assert.Equal(
            [assemblyPath, "--urls", "http://localhost:5229"],
            command.ArgumentList.ToArray());
        Assert.Equal(publishDirectory, command.WorkingDirectory);
        Assert.False(command.Environment.ContainsKey(AspNetCoreProjectEnvironmentNames.DotNetWatchRestartOnRudeEdit));
    }

    [Fact]
    public void CommandFactory_CreatesExecutableCommand()
    {
        var executablePath = CreateFullPath("repo", "bin", "Release", "net11.0", "Api.dll");
        var executableDirectory = Path.GetDirectoryName(executablePath)!;
        var resource = CreateResource(
            projectPath: null,
            executablePath: "bin/Release/net11.0/Api.dll",
            arguments: "--urls http://localhost:5229",
            hotReload: true,
            useLaunchSettings: true);
        var command = new AspNetCoreProjectProcessCommandFactory()
            .CreateExecutableStartInfo(resource, executablePath);

        Assert.Equal("dotnet", command.FileName);
        Assert.Equal(
            [executablePath, "--urls", "http://localhost:5229"],
            command.ArgumentList.ToArray());
        Assert.Equal(executableDirectory, command.WorkingDirectory);
        Assert.False(command.Environment.ContainsKey(AspNetCoreProjectEnvironmentNames.DotNetWatchRestartOnRudeEdit));
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsDiagnosticWhenProjectFileIsMissing()
    {
        var resource = CreateResource("missing/CloudShell.Missing.csproj");
        var controller = new AspNetCoreProjectProcessRuntimeController();

        var diagnostics = await controller.ExecuteAsync(
            resource,
            AspNetCoreProjectResourceTypeProvider.Operations.Start);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("application.aspNetCoreProject.projectFileMissing", diagnostic.Code);
        Assert.Equal(resource.EffectiveResourceId, diagnostic.Target);
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsDiagnosticWhenExecutableFileIsMissing()
    {
        var resource = CreateResource(
            projectPath: null,
            executablePath: "missing/CloudShell.Missing.dll");
        var controller = new AspNetCoreProjectProcessRuntimeController();

        var diagnostics = await controller.ExecuteAsync(
            resource,
            AspNetCoreProjectResourceTypeProvider.Operations.Start);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("application.dotnetApp.executableFileMissing", diagnostic.Code);
        Assert.Equal(AspNetCoreProjectResourceTypeProvider.Attributes.ExecutablePath, diagnostic.Target);
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsDiagnosticWhenArtifactMaterializerIsUnavailable()
    {
        var resource = CreateArtifactResource(new ApplicationArtifactReference(
            "deployment-artifact:application.dotnet-app:api",
            "rev-1",
            "zip",
            "abc123",
            128,
            ".",
            "dotnetPublishedOutput"));
        var controller = new AspNetCoreProjectProcessRuntimeController();

        var diagnostics = await controller.ExecuteAsync(
            resource,
            AspNetCoreProjectResourceTypeProvider.Operations.Start);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(ResourceDefinitionDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal("application.artifact.materializerUnavailable", diagnostic.Code);
    }

    [Fact]
    public async Task ApplicationArtifactMaterializer_ExtractsZipRevisionAndResolvesEntryPath()
    {
        var resource = CreateArtifactResource(new ApplicationArtifactReference(
            "deployment-artifact:application.dotnet-app:api",
            "rev-1",
            "zip",
            "hash-one",
            128,
            "publish",
            "dotnetPublishedOutput"));
        var store = new InMemoryDeploymentArtifactContentStore(CreateZip(
            ("publish/Api.dll", "assembly"),
            ("publish/Api.runtimeconfig.json", "{}")));
        var materializer = new ApplicationArtifactMaterializer(store);
        var artifactFolder = Path.Combine(
            Path.GetTempPath(),
            $"cloudshell-tests-{Guid.NewGuid():N}");

        var result = await materializer.MaterializeAsync(
            resource,
            resource.Attributes.GetObject<ApplicationArtifactReference>(ApplicationArtifactAttributeIds.Source)!,
            artifactFolder);
        var secondArtifact = new ApplicationArtifactReference(
            "deployment-artifact:application.dotnet-app:api",
            "rev-2",
            "zip",
            "hash-two",
            128,
            "publish",
            "dotnetPublishedOutput");
        var second = await materializer.MaterializeAsync(
            resource,
            secondArtifact,
            artifactFolder);

        Assert.NotEqual(artifactFolder, result.RootDirectory);
        Assert.StartsWith(Path.Combine(artifactFolder, "revisions"), result.RootDirectory, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(result.RootDirectory, "publish"), result.EntryPath);
        Assert.True(File.Exists(Path.Combine(result.EntryPath, "Api.dll")));
        Assert.NotEqual(result.RootDirectory, second.RootDirectory);
        Assert.True(File.Exists(Path.Combine(result.EntryPath, "Api.dll")));
        Assert.True(File.Exists(Path.Combine(second.EntryPath, "Api.dll")));
    }

    [Fact]
    public void GetStatus_ReturnsStoppedWhenProcessIsNotTracked()
    {
        var resource = CreateResource("src/Api/Api.csproj");
        var controller = new AspNetCoreProjectProcessRuntimeController();

        var status = controller.GetStatus(resource);

        Assert.Equal(AspNetCoreProjectRuntimeStatus.Stopped, status);
    }

    [Fact]
    public void NoopRuntimeController_ReturnsUnknownStatus()
    {
        var resource = CreateResource("src/Api/Api.csproj");
        var controller = new NoopAspNetCoreProjectRuntimeController();

        var status = controller.GetStatus(resource);

        Assert.Equal(AspNetCoreProjectRuntimeStatus.Unknown, status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ExecuteAsync_StartsProjectReferenceApiFromEndpointRequestAttributes()
    {
        var port = GetFreeTcpPort();
        var projectPath = Path.Combine(
            FindRepositoryRoot(),
            "samples",
            "ProjectReference",
            "Api",
            "CloudShell.ProjectReferenceApi.csproj");
        var resource = CreateResource(
            projectPath,
            hotReload: false,
            useLaunchSettings: false,
            endpointRequests:
            [
                new(
                    "http",
                    "http",
                    Host: "127.0.0.1",
                    Port: port,
                    Exposure: "Local")
            ]);

        await using var controller = new AspNetCoreProjectProcessRuntimeController(
            environmentProviders:
            [
                new FixedAspNetCoreProjectRuntimeEnvironmentProvider(
                    new Dictionary<string, string>
                    {
                        ["CLOUDSHELL_PROJECT_REFERENCE_ENVIRONMENT_TAG"] =
                            "graph-runtime-provider"
                    })
            ]);

        var diagnostics = await controller.ExecuteAsync(
            resource,
            AspNetCoreProjectResourceTypeProvider.Operations.Start);

        Assert.Empty(diagnostics);
        Assert.Equal(AspNetCoreProjectRuntimeStatus.Running, controller.GetStatus(resource));

        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(2)
        };
        var response = await GetHealthyResponseAsync(
            httpClient,
            $"http://127.0.0.1:{port}/health");

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"ok\"", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Project Reference API", body, StringComparison.Ordinal);
        Assert.Contains("graph-runtime-provider", body, StringComparison.Ordinal);
        var output = await WaitForOutputAsync(controller, resource.EffectiveResourceId);
        Assert.NotEmpty(output);

        var stopDiagnostics = await controller.ExecuteAsync(
            resource,
            AspNetCoreProjectResourceTypeProvider.Operations.Stop);

        Assert.Empty(stopDiagnostics);
        Assert.Equal(AspNetCoreProjectRuntimeStatus.Stopped, controller.GetStatus(resource));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task ExecuteAsync_StartsProjectReferenceApiFromExecutablePath()
    {
        var port = GetFreeTcpPort();
        var repositoryRoot = FindRepositoryRoot();
        var projectPath = Path.Combine(
            repositoryRoot,
            "samples",
            "ProjectReference",
            "Api",
            "CloudShell.ProjectReferenceApi.csproj");
        var publishDirectory = Path.Combine(
            Path.GetTempPath(),
            $"cloudshell-dotnet-app-executable-{Guid.NewGuid():N}");
        Directory.CreateDirectory(publishDirectory);

        try
        {
            await RunProcessAsync(
                "dotnet",
                [
                    "publish",
                    projectPath,
                    "--disable-build-servers",
                    "--configuration",
                    "Release",
                    "--output",
                    publishDirectory,
                    "--no-restore"
                ],
                repositoryRoot,
                TimeSpan.FromMinutes(2));
            var resource = CreateResource(
                projectPath: null,
                executablePath: Path.Combine(publishDirectory, "CloudShell.ProjectReferenceApi.dll"),
                arguments: $"--urls http://127.0.0.1:{port}");

            await using var controller = new AspNetCoreProjectProcessRuntimeController(
                environmentProviders:
                [
                    new FixedAspNetCoreProjectRuntimeEnvironmentProvider(
                        new Dictionary<string, string>
                        {
                            ["CLOUDSHELL_PROJECT_REFERENCE_ENVIRONMENT_TAG"] =
                                "graph-runtime-provider"
                        })
                ]);

            var diagnostics = await controller.ExecuteAsync(
                resource,
                AspNetCoreProjectResourceTypeProvider.Operations.Start);

            Assert.Empty(diagnostics);
            Assert.Equal(AspNetCoreProjectRuntimeStatus.Running, controller.GetStatus(resource));

            using var httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(2)
            };
            var response = await GetHealthyResponseAsync(
                httpClient,
                $"http://127.0.0.1:{port}/health");

            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("\"status\":\"ok\"", body, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Project Reference API", body, StringComparison.Ordinal);
            Assert.Contains("graph-runtime-provider", body, StringComparison.Ordinal);

            var stopDiagnostics = await controller.ExecuteAsync(
                resource,
                AspNetCoreProjectResourceTypeProvider.Operations.Stop);

            Assert.Empty(stopDiagnostics);
            Assert.Equal(AspNetCoreProjectRuntimeStatus.Stopped, controller.GetStatus(resource));
        }
        finally
        {
            if (Directory.Exists(publishDirectory))
            {
                Directory.Delete(publishDirectory, recursive: true);
            }
        }
    }

    private static Resource CreateResource(
        string? projectPath,
        string name = "api",
        string? resourceId = null,
        string? executablePath = null,
        string? arguments = null,
        bool? hotReload = null,
        bool? useLaunchSettings = null,
        IReadOnlyList<NetworkingEndpointRequestValue>? endpointRequests = null,
        IReadOnlyDictionary<string, AspNetCoreProjectEnvironmentVariableValue>? environmentVariables = null,
        IReadOnlyList<ResourceReference>? references = null,
        string? serviceDiscoveryName = null)
    {
        var resolver = new ResourceResolver(
            [AspNetCoreProjectResourceTypeProvider.ClassDefinition],
            [new AspNetCoreProjectResourceTypeProvider().TypeDefinition],
            attributeValueShapeProviders:
            [
                new NetworkingEndpointShapeProvider(),
                new AspNetCoreProjectShapeProvider()
            ]);

        return resolver.Resolve(CreateState(
            name,
            projectPath,
            resourceId,
            executablePath,
            arguments,
            hotReload,
            useLaunchSettings,
            endpointRequests,
            environmentVariables,
            references,
            serviceDiscoveryName));
    }

    private static string CreateFullPath(params string[] paths) =>
        Path.GetFullPath(Path.Combine(PrependTempPath(paths)));

    private static string[] PrependTempPath(string[] paths)
    {
        var segments = new string[paths.Length + 1];
        segments[0] = Path.GetTempPath();
        Array.Copy(paths, 0, segments, 1, paths.Length);
        return segments;
    }

    private static Resource CreateArtifactResource(
        ApplicationArtifactReference artifact)
    {
        var resolver = new ResourceResolver(
            [AspNetCoreProjectResourceTypeProvider.ClassDefinition],
            [new AspNetCoreProjectResourceTypeProvider().TypeDefinition],
            attributeValueShapeProviders:
            [
                new NetworkingEndpointShapeProvider(),
                new AspNetCoreProjectShapeProvider()
            ]);

        return resolver.Resolve(new ResourceDefinition(
            "api",
            AspNetCoreProjectResourceTypeProvider.ResourceTypeId,
            ResourceId: "application.dotnet-app:api",
            ProviderId: AspNetCoreProjectResourceTypeProvider.ProviderId,
            Attributes: new ResourceAttributeValueMap(
                new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                {
                    [ApplicationArtifactAttributeIds.SourceKind] =
                        ResourceAttributeValue.String(DeploymentArtifactSourceKinds.UploadedArtifact),
                    [ApplicationArtifactAttributeIds.SourceOwner] =
                        ResourceAttributeValue.String(ApplicationArtifactAttributeIds.ResourceManagerUiSourceOwner),
                    [ApplicationArtifactAttributeIds.Enabled] =
                        ResourceAttributeValue.Boolean(true),
                    [ApplicationArtifactAttributeIds.Source] =
                        ResourceAttributeValue.FromObject(artifact)
                })));
    }

    private static ResourceGraphState CreateState(
        string name,
        string? projectPath,
        string? resourceId = null,
        string? executablePath = null,
        string? arguments = null,
        bool? hotReload = null,
        bool? useLaunchSettings = null,
        IReadOnlyList<NetworkingEndpointRequestValue>? endpointRequests = null,
        IReadOnlyDictionary<string, AspNetCoreProjectEnvironmentVariableValue>? environmentVariables = null,
        IReadOnlyList<ResourceReference>? references = null,
        string? serviceDiscoveryName = null)
    {
        var attributes = new Dictionary<ResourceAttributeId, ResourceAttributeValue>();

        if (projectPath is not null)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath] = projectPath;
        }

        if (executablePath is not null)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.ExecutablePath] = executablePath;
        }

        if (arguments is not null)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.ProjectArguments] =
                arguments;
        }

        if (hotReload.HasValue)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.HotReload] =
                hotReload.Value;
        }

        if (useLaunchSettings.HasValue)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.UseLaunchSettings] =
                useLaunchSettings.Value;
        }

        if (endpointRequests is not null)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.EndpointRequests] =
                ResourceAttributeValue.FromObject(endpointRequests);
        }

        if (environmentVariables is not null)
        {
            attributes[EnvironmentVariablesCapabilityProvider.AttributeId] =
                ResourceAttributeValue.FromObject(environmentVariables.ToDictionary(
                    variable => variable.Key,
                    variable => new ResourceEnvironmentVariableValue(
                        variable.Value.Value,
                        variable.Value.ConfigurationSettingRef,
                        variable.Value.SecretRef),
                    StringComparer.OrdinalIgnoreCase));
        }

        if (serviceDiscoveryName is not null)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.ServiceDiscoveryName] =
                serviceDiscoveryName;
        }

        if (references is not null)
        {
            attributes[AspNetCoreProjectResourceTypeProvider.Attributes.References] =
                ResourceAttributeValue.FromObject(references);
        }

        return new ResourceGraphState(
            name,
            AspNetCoreProjectResourceTypeProvider.ResourceTypeId,
            ResourceId: resourceId,
            ProviderId: AspNetCoreProjectResourceTypeProvider.ProviderId,
            Attributes: attributes);
    }

    private static async Task<HttpResponseMessage> GetHealthyResponseAsync(
        HttpClient httpClient,
        string requestUri)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(60);
        Exception? lastException = null;

        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                var response = await httpClient.GetAsync(requestUri);
                if (response.IsSuccessStatusCode)
                {
                    return response;
                }

                response.Dispose();
            }
            catch (HttpRequestException exception)
            {
                lastException = exception;
            }
            catch (TaskCanceledException exception)
            {
                lastException = exception;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        throw new TimeoutException(
            $"Timed out waiting for .NET app health endpoint '{requestUri}'.",
            lastException);
    }

    private static async Task<IReadOnlyList<AspNetCoreProjectRuntimeOutputEntry>> WaitForOutputAsync(
        IAspNetCoreProjectRuntimeOutputReader outputReader,
        string resourceId)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var output = outputReader.ReadOutput(resourceId);
            if (output.Count > 0)
            {
                return output;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        return [];
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CloudShell.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            "Could not locate the CloudShell repository root.");
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task RunProcessAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ??
            throw new InvalidOperationException($"Could not start '{fileName}'.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        try
        {
            await Task.WhenAll(process.WaitForExitAsync(), stdout, stderr).WaitAsync(timeout);
        }
        catch
        {
            TryKill(process);
            throw;
        }

        Assert.True(
            process.ExitCode == 0,
            $"{fileName} {string.Join(' ', arguments)} exited with {process.ExitCode}.{Environment.NewLine}{await stdout}{Environment.NewLine}{await stderr}");
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best-effort cleanup for failed integration processes.
        }
    }

    private static byte[] CreateZip(params (string Path, string Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                var entry = archive.CreateEntry(path);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
        }

        return output.ToArray();
    }

    private sealed class FixedAspNetCoreProjectRuntimeEnvironmentProvider(
        IReadOnlyDictionary<string, string> variables) : IAspNetCoreProjectRuntimeEnvironmentProvider
    {
        public ValueTask<IReadOnlyDictionary<string, string>> ResolveAsync(
            Resource resource,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(variables);
    }

    private sealed class InMemoryDeploymentArtifactContentStore(byte[] content) : IDeploymentArtifactContentStore
    {
        public Task<Stream> OpenDeploymentArtifactContentAsync(
            string resourceId,
            string artifactId,
            string revisionId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(content));
    }

    private sealed class FixedConfigurationSettingReferenceResolver : IConfigurationSettingReferenceResolver
    {
        public ResourceSettingResolutionResult ResolveConfigurationSetting(
            ConfigurationSettingReference reference,
            ResourceSettingResolutionContext context) =>
            reference is
            {
                StoreResourceId: "configuration.store:sample-app",
                SettingName: "Sample:Message"
            }
                ? ResourceSettingResolutionResult.Resolved("Hello from configuration")
                : ResourceSettingResolutionResult.Failed("Configuration setting not found.");
    }

    private sealed class FixedSecretReferenceResolver : ISecretReferenceResolver
    {
        public ValueTask<ResourceSettingResolutionResult> ResolveSecretAsync(
            SecretReference reference,
            ResourceSettingResolutionContext context,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(reference is
            {
                VaultResourceId: "secrets.vault:sample-app",
                SecretName: "sample-api-key"
            }
                ? ResourceSettingResolutionResult.Resolved("secret-value")
                : ResourceSettingResolutionResult.Failed("Secret not found."));
    }
}

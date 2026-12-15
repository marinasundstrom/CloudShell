using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceModel;
using Microsoft.Extensions.Configuration;
using GraphState = CloudShell.ResourceModel.ResourceState;

namespace CloudShell.ControlPlane.Tests;

public sealed class ContainerHostCommandPlatformTests
{
    [Fact]
    public void AppleDiscoveryUsesNativeContainerIdsInsteadOfDockerFormatting()
    {
        var adapter = new AppleContainerHostCommandAdapter();
        Assert.Equal(new[] { "list", "--all", "--quiet" }, adapter.AdaptArguments(["ps", "-a", "--format", "{{.Names}}"]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiscoveryLabelsKeepStableNamesSeparateFromDisplayNames(bool scoped)
    {
        var resource = new GraphState("orders", SqlServerResourceTypeProvider.ResourceTypeId,
            "application.sql-server:orders", DisplayName: "Orders database");
        var graph = new ResourceGraphModel(new InMemoryResourceStateProvider([resource]));
        var platform = new ContainerHostCommandPlatform([], new TestHostToolResolver("docker"),
            graph: graph, environmentScope: scoped ? new("team-host", "production") : null);
        var labels = platform.CreatePlan(resource.EffectiveResourceId).SystemLabels;

        Assert.Equal("true", labels["cloudshell.managed"]);
        Assert.Equal("orders", labels["cloudshell.resource.name"]);
        Assert.Equal("Orders database", labels["cloudshell.resource.display-name"]);
        Assert.Equal(resource.EffectiveResourceId, labels["cloudshell.resource.id"]);
        Assert.Equal(scoped, labels.ContainsKey("cloudshell.instance.id"));
        Assert.Equal(scoped, labels.ContainsKey("cloudshell.environment.id"));
        Assert.DoesNotContain(labels.Keys, key => key.StartsWith("com.docker.compose."));
        Assert.Empty(platform.CreatePlan().SystemLabels);
    }

    [Theory]
    [InlineData(ContainerHostKind.Docker)]
    [InlineData(ContainerHostKind.Podman)]
    [InlineData(ContainerHostKind.AppleContainer)]
    public void CreationCarriesEnvironmentLabelsWithoutChangingLifecycleArguments(ContainerHostKind kind)
    {
        IContainerHostCommandAdapter adapter = kind switch
        {
            ContainerHostKind.Podman => new PodmanContainerHostCommandAdapter(),
            ContainerHostKind.AppleContainer => new AppleContainerHostCommandAdapter(),
            _ => new DockerCompatibleContainerHostCommandAdapter()
        };
        var host = new ContainerHostDescriptor("host", "Host", kind, "");
        var plan = ContainerHostCommandPlan.Available(host, adapter.ResolveExecutable(host), adapter) with
        { SystemLabels = new Dictionary<string, string> { ["cloudshell.environment.id"] = "production", ["cloudshell.resource.id"] = "worker" } };
        var run = plan.CreateStartInfo(["run", "--name", "existing-name", "image"]);
        Assert.Contains("cloudshell.environment.id=production", run.ArgumentList);
        Assert.Contains("cloudshell.resource.id=worker", run.ArgumentList);
        Assert.Contains("existing-name", run.ArgumentList);
        Assert.Equal(new[] { "start", "existing-name" }, plan.CreateStartInfo(["start", "existing-name"]).ArgumentList);
    }

    [Theory]
    [InlineData("unix:///var/run/docker.sock", null, null, "localhost", "127.0.0.1:14334:1433")]
    [InlineData("ssh://docker.example.test", null, null, "docker.example.test", "0.0.0.0:14334:1433")]
    [InlineData("tcp://docker.example.test:2376", "sql.example.test", "192.0.2.10", "sql.example.test", "192.0.2.10:14334:1433")]
    [InlineData("ssh://docker.example.test", "2001:db8::12", "::1", "2001:db8::12", "[::1]:14334:1433")]
    [InlineData(null, null, null, "localhost", "127.0.0.1:14334:1433")]
    [InlineData("npipe://./pipe/docker_engine", null, null, "localhost", "127.0.0.1:14334:1433")]
    [InlineData("tcp://localhost:2375", null, null, "localhost", "127.0.0.1:14334:1433")]
    [InlineData("tcp://127.0.0.1:2375", null, null, "localhost", "127.0.0.1:14334:1433")]
    [InlineData("tcp://[::1]:2375", null, null, "localhost", "127.0.0.1:14334:1433")]
    [InlineData("ssh://user@docker.example.test", null, null, "docker.example.test", "0.0.0.0:14334:1433")]
    [InlineData("tcp://192.0.2.10:2376", null, null, "192.0.2.10", "0.0.0.0:14334:1433")]
    [InlineData("https://docker.example.test:2376", "services.example.test", null, "services.example.test", "0.0.0.0:14334:1433")]
    [InlineData("http://docker.example.test:2375", null, null, "docker.example.test", "0.0.0.0:14334:1433")]
    [InlineData("tcp://[2001:db8::12]:2376", null, null, "2001:db8::12", "[::]:14334:1433")]
    [InlineData("ssh://docker.example.test", "localhost", "127.0.0.1", "localhost", "127.0.0.1:14334:1433")]
    [InlineData("unix:///var/run/docker.sock", "services.example.test", null, "services.example.test", "127.0.0.1:14334:1433")]
    public void Connectivity_SeparatesServiceHostFromPublishAddress(
        string? endpoint,
        string? serviceHost,
        string? bindAddress,
        string expectedHost,
        string expectedPublish)
    {
        var connectivity = ContainerHostConnectivity.Resolve(endpoint, serviceHost, bindAddress);

        Assert.Equal(expectedHost, connectivity.ResolveServiceHost("localhost"));
        Assert.Equal("existing.example.test", connectivity.ResolveServiceHost("existing.example.test"));
        Assert.Equal(expectedPublish, connectivity.FormatPort(14334, 1433));
    }

    [Theory]
    [InlineData("unix:///var/run/docker.sock", "127.0.0.1:14334:1433")]
    [InlineData("ssh://docker.example.test", "0.0.0.0:14334:1433")]
    public void CreatePlan_InfersPublicationForConfiguredAndGraphHosts(string endpoint, string expectedPublish)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CloudShell:Docker:Endpoint"] = endpoint
        }).Build();
        var host = new ContainerHostResourceDefinitionBuilder("selected").UseDocker(endpoint);
        var sql = GraphState.FromDefinition(new SqlServerResourceDefinitionBuilder("selected")
            .UseContainerHost(host).Build());
        var graph = new ResourceGraphModel(new InMemoryResourceStateProvider(
            [GraphState.FromDefinition(host.Build()), sql]));
        var platform = new ContainerHostCommandPlatform([], new TestHostToolResolver("docker"),
            configuration: configuration, graph: graph);

        Assert.Equal(expectedPublish, platform.CreatePlan().Connectivity.FormatPort(14334, 1433));
        Assert.Equal(expectedPublish, platform.CreatePlan(sql.EffectiveResourceId).Connectivity.FormatPort(14334, 1433));
    }

    [Fact]
    public void CreatePlan_KeepsMixedHostPublicationIndependentPerResource()
    {
        var local = new ContainerHostResourceDefinitionBuilder("local").UseDocker("unix:///var/run/docker.sock");
        var remoteA = new ContainerHostResourceDefinitionBuilder("remote-a").UseDocker("ssh://docker-a.example.test");
        var remoteB = new ContainerHostResourceDefinitionBuilder("remote-b").UseDocker("tcp://192.0.2.20:2376")
            .WithPortBindAddress("192.0.2.20");
        var hosts = new[] { local, remoteA, remoteB };
        var workloads = hosts.Select((host, index) => GraphState.FromDefinition(
            new SqlServerResourceDefinitionBuilder($"sql-{index}").UseContainerHost(host).Build())).ToArray();
        var implicitHostId = ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId;
        var implicitSql = new GraphState("implicit", SqlServerResourceTypeProvider.ResourceTypeId,
            "application.sql-server:implicit",
            DependsOn: [ResourceReference.DependsOnResourceId(implicitHostId, ContainerHostResourceTypeProvider.ResourceTypeId)]);
        var graph = new ResourceGraphModel(new InMemoryResourceStateProvider(
            [.. hosts.Select(host => GraphState.FromDefinition(host.Build())), .. workloads,
                new GraphState("default", ContainerHostResourceTypeProvider.ResourceTypeId, implicitHostId), implicitSql]));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CloudShell:Docker:Endpoint"] = "unix:///var/run/docker.sock"
        }).Build();
        var platform = new ContainerHostCommandPlatform([], new TestHostToolResolver("docker"),
            configuration: configuration, graph: graph);

        // Resolve remote hosts first to catch accidental sharing with subsequent local plans.
        var planA = platform.CreatePlan(workloads[1].EffectiveResourceId);
        var planB = platform.CreatePlan(workloads[2].EffectiveResourceId);
        Assert.Equal("http://docker-a.example.test:8080", planA.Connectivity.ServiceUrl("http", 8080));
        Assert.Equal("0.0.0.0:8080:80", planA.Connectivity.FormatPort(8080, 80));
        Assert.Equal("ssh://docker-a.example.test", planA.CreateStartInfo(["ps"]).Environment["DOCKER_HOST"]);
        Assert.Equal("http://192.0.2.20:8080", planB.Connectivity.ServiceUrl("http", 8080));
        Assert.Equal("192.0.2.20:8080:80", planB.Connectivity.FormatPort(8080, 80));
        Assert.Equal("tcp://192.0.2.20:2376", planB.CreateStartInfo(["ps"]).Environment["DOCKER_HOST"]);
        foreach (var resourceId in new[] { workloads[0].EffectiveResourceId, implicitSql.EffectiveResourceId })
        {
            var plan = platform.CreatePlan(resourceId);
            Assert.Equal("http://localhost:8080", plan.Connectivity.ServiceUrl("http", 8080));
            Assert.Equal("127.0.0.1:8080:80", plan.Connectivity.FormatPort(8080, 80));
            Assert.Equal("unix:///var/run/docker.sock", plan.CreateStartInfo(["ps"]).Environment["DOCKER_HOST"]);
        }
    }

    [Fact]
    public void CreatePlan_UsesSelectedGraphHostAndKeepsDefaultDockerSettingsSeparate()
    {
        const string remoteResourceId = "application.sql-server:remote";
        const string defaultResourceId = "application.sql-server:implicit";
        var implicitHostId = ContainerHostResourceDefinitionBuilderExtensions.DefaultContainerHostResourceId;
        var remoteHost = new ContainerHostResourceDefinitionBuilder("remote")
            .UseDocker("ssh://docker.remote.test")
            .WithServiceHost("sql.remote.test")
            .WithPortBindAddress("192.0.2.201");
        var remote = GraphState.FromDefinition(remoteHost.Build());
        var sql = GraphState.FromDefinition(new SqlServerResourceDefinitionBuilder("remote")
            .WithTcpEndpoint(host: "localhost", port: 14334)
            .UseContainerHost(remoteHost)
            .Build());
        var graph = new ResourceGraphModel(new InMemoryResourceStateProvider(
        [
            remote,
            new GraphState("default", ContainerHostResourceTypeProvider.ResourceTypeId, implicitHostId),
            sql,
            new GraphState("implicit", SqlServerResourceTypeProvider.ResourceTypeId, defaultResourceId,
                DependsOn: [ResourceReference.DependsOnResourceId(implicitHostId, ContainerHostResourceTypeProvider.ResourceTypeId)])
        ]));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CloudShell:Docker:Endpoint"] = "ssh://docker.default.test",
            ["CloudShell:Docker:ServiceHost"] = "sql.default.test",
            ["CloudShell:Docker:PortBindAddress"] = "192.0.2.200"
        }).Build();
        var platform = new ContainerHostCommandPlatform([], new TestHostToolResolver("docker"),
            configuration: configuration, graph: graph);

        var explicitPlan = platform.CreatePlan(remoteResourceId);
        var implicitPlan = platform.CreatePlan(defaultResourceId);

        Assert.Equal(remote.EffectiveResourceId, explicitPlan.Host?.Id);
        Assert.Equal("ssh://docker.remote.test", explicitPlan.CreateStartInfo(["ps"]).Environment["DOCKER_HOST"]);
        Assert.Equal("sql.remote.test", explicitPlan.Connectivity.ResolveServiceHost("localhost"));
        Assert.Equal("192.0.2.201:14334:1433", explicitPlan.Connectivity.FormatPort(14334, 1433));
        Assert.Equal("ssh://docker.default.test", implicitPlan.CreateStartInfo(["ps"]).Environment["DOCKER_HOST"]);
        Assert.Equal("sql.default.test", implicitPlan.Connectivity.ResolveServiceHost("localhost"));
        Assert.Equal("192.0.2.200:14334:1433", implicitPlan.Connectivity.FormatPort(14334, 1433));

        var sqlType = new SqlServerResourceTypeProvider();
        var resolver = new ResourceResolver([SqlServerResourceTypeProvider.ClassDefinition], [sqlType.TypeDefinition]);
        var resource = resolver.Resolve(sql);
        var projection = new SqlServerResourceManagerEndpointProjectionProvider(platform).GetEndpointProjection(resource);
        Assert.Equal("sql.remote.test:14334", Assert.Single(projection!.ResourceEndpointNetworkMappings).Address);
        Assert.True(ResourceModelSqlServerConnectionSupport.TryCreateAdministratorConnectionString(
            resource, configuration, "master", out var connectionString, platform));
        Assert.Equal("sql.remote.test,14334", new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString).DataSource);
    }

    [Fact]
    public void CreatePlan_UsesDockerExecutableWhenNoHostIsConfigured()
    {
        var platform = new ContainerHostCommandPlatform(
            [],
            new TestHostToolResolver("docker"));

        var plan = platform.CreatePlan();
        var startInfo = plan.CreateStartInfo(["ps"]);

        Assert.True(plan.IsAvailable);
        Assert.Equal("docker", plan.Executable);
        Assert.Equal("docker", startInfo.FileName);
        Assert.Equal(["ps"], startInfo.ArgumentList);
        Assert.False(startInfo.Environment.ContainsKey("DOCKER_HOST"));
        Assert.False(startInfo.Environment.ContainsKey("CONTAINER_HOST"));
    }

    [Fact]
    public void CreatePlan_UsesPodmanExecutableAndContainerHostEnvironment()
    {
        var host = new ContainerHostDescriptor(
            "podman:default",
            "Default Podman",
            ContainerHostKind.Podman,
            "unix:///run/user/501/podman/podman.sock");
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver("podman"));

        var plan = platform.CreatePlan();
        var startInfo = plan.CreateStartInfo(["ps"]);

        Assert.True(plan.IsAvailable);
        Assert.Equal("podman", startInfo.FileName);
        Assert.Equal("unix:///run/user/501/podman/podman.sock", startInfo.Environment["CONTAINER_HOST"]);
        Assert.False(startInfo.Environment.ContainsKey("DOCKER_HOST"));
    }

    [Fact]
    public void CreatePlan_UsesDockerHostEnvironmentForDockerCompatibleHost()
    {
        var host = new ContainerHostDescriptor(
            "docker:remote",
            "Remote Docker",
            ContainerHostKind.Docker,
            "tcp://docker.example.test:2376");
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver("docker"));

        var plan = platform.CreatePlan();
        var startInfo = plan.CreateStartInfo(["ps"]);

        Assert.True(plan.IsAvailable);
        Assert.Equal("docker", startInfo.FileName);
        Assert.Equal("tcp://docker.example.test:2376", startInfo.Environment["DOCKER_HOST"]);
        Assert.False(startInfo.Environment.ContainsKey("CONTAINER_HOST"));
    }

    [Fact]
    public void CreatePlan_ReportsCustomExecutableUnavailableReason()
    {
        var host = new ContainerHostDescriptor(
            "docker:custom",
            "Custom Docker",
            ContainerHostKind.Docker,
            "tcp://docker.example.test:2376",
            Metadata: new Dictionary<string, string>
            {
                [ContainerHostCommandPlatform.ExecutableMetadataKey] = "/opt/docker/bin/docker"
            });
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver());

        var plan = platform.CreatePlan();

        Assert.False(plan.IsAvailable);
        Assert.Equal("/opt/docker/bin/docker", plan.Executable);
        Assert.Contains("Configured Docker executable '/opt/docker/bin/docker' is unavailable", plan.UnavailableReason);
        Assert.Contains(ContainerHostCommandPlatform.ExecutableMetadataKey, plan.UnavailableReason);
    }

    [Fact]
    public void CreatePlan_UsesCustomExecutableMetadataWhenAvailable()
    {
        var host = new ContainerHostDescriptor(
            "docker:custom",
            "Custom Docker",
            ContainerHostKind.Docker,
            "tcp://docker.example.test:2376",
            Metadata: new Dictionary<string, string>
            {
                [ContainerHostCommandPlatform.ExecutableMetadataKey] = "docker-custom"
            });
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver("docker-custom"));

        var plan = platform.CreatePlan();
        var startInfo = plan.CreateStartInfo(["ps"]);

        Assert.True(plan.IsAvailable);
        Assert.Equal("docker-custom", startInfo.FileName);
        Assert.Equal("tcp://docker.example.test:2376", startInfo.Environment["DOCKER_HOST"]);
    }

    [Fact]
    public void CreatePlan_UsesCustomExecutableMetadataForPodmanHostWhenAvailable()
    {
        var host = new ContainerHostDescriptor(
            "podman:custom",
            "Custom Podman",
            ContainerHostKind.Podman,
            "unix:///run/user/501/podman/podman.sock",
            Metadata: new Dictionary<string, string>
            {
                [ContainerHostCommandPlatform.ExecutableMetadataKey] = "podman-custom"
            });
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver("podman-custom"));

        var plan = platform.CreatePlan();
        var startInfo = plan.CreateStartInfo(["ps"]);

        Assert.True(plan.IsAvailable);
        Assert.Equal("podman-custom", startInfo.FileName);
        Assert.Equal("unix:///run/user/501/podman/podman.sock", startInfo.Environment["CONTAINER_HOST"]);
    }

    [Fact]
    public void CreatePlan_RequiresExplicitAdapterForUnsupportedProviderNativeRuntime()
    {
        var host = new ContainerHostDescriptor(
            "wsl:default",
            "WSL Container",
            ContainerHostKind.WslContainer,
            "local://container-runtime");
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver("docker", "container", "wslc.exe"));

        var plan = platform.CreatePlan();

        Assert.False(plan.IsAvailable);
        Assert.Empty(plan.Executable);
        Assert.Contains("host kind 'WslContainer'", plan.UnavailableReason);
        Assert.Contains(nameof(IContainerHostCommandAdapter), plan.UnavailableReason);
    }

    [Fact]
    public void CreatePlan_UsesAppleContainerAdapterWithoutDockerEnvironment()
    {
        var host = new ContainerHostDescriptor(
            "apple:default",
            "Apple Container",
            ContainerHostKind.AppleContainer,
            "local://apple-container");
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver("container"));

        var plan = platform.CreatePlan();
        var startInfo = plan.CreateStartInfo(
            ["container", "inspect", "--format", "{{.State.Status}}", "api"]);

        Assert.True(plan.IsAvailable);
        Assert.Equal("container", startInfo.FileName);
        Assert.Equal(["inspect", "api"], startInfo.ArgumentList);
        Assert.False(startInfo.Environment.ContainsKey("DOCKER_HOST"));
        Assert.False(startInfo.Environment.ContainsKey("CONTAINER_HOST"));
    }

    [Fact]
    public void AppleContainerAdapter_AdaptsLifecycleAndRunArguments()
    {
        var adapter = new AppleContainerHostCommandAdapter();

        Assert.Equal(
            ["delete", "--force", "api"],
            adapter.AdaptArguments(["rm", "-f", "api"]));
        Assert.Equal(
            ["network", "delete", "cloudshell"],
            adapter.AdaptArguments(["network", "rm", "cloudshell"]));
        Assert.Equal(
            ["inspect", "api"],
            adapter.AdaptArguments(["container", "inspect", "api"]));
        Assert.Equal(
            ["run", "-d", "--name", "api", "--network", "cloudshell", "alpine"],
            adapter.AdaptArguments(
                ["run", "-d", "--name", "api", "--network", "cloudshell", "--network-alias", "api-1", "alpine"]));
        Assert.Equal(
            ["logs", "-n", "20", "api"],
            adapter.AdaptArguments(
                ["logs", "--timestamps", "--tail", "20", "--until", "2026-08-13T12:00:00Z", "api"]));
    }

    [Fact]
    public void AppleContainerAdapter_AdaptsInspectOutput()
    {
        const string inspect =
            """
            [{"configuration":{"labels":{"cloudshell.replica-group-id":"group-1"}},"id":"api","status":{"state":"running"}}]
            """;
        var adapter = new AppleContainerHostCommandAdapter();

        Assert.Equal(
            "running",
            adapter.AdaptOutput(
                ["container", "inspect", "--format", "{{.State.Status}}", "api"],
                inspect));
        Assert.Equal(
            "group-1",
            adapter.AdaptOutput(
                ["container", "inspect", "--format", "{{ index .Config.Labels \"cloudshell.replica-group-id\" }}", "api"],
                inspect));

    }

    [Fact]
    public void CreatePlan_UsesRegisteredProviderNativeAdapter()
    {
        var host = new ContainerHostDescriptor(
            "wsl:default",
            "WSL Containers",
            ContainerHostKind.WslContainer,
            "local://wsl-container");
        var platform = new ContainerHostCommandPlatform(
            [new StaticContainerHostProvider(host)],
            new TestHostToolResolver("wslc.exe"),
            [new TestWslContainerCommandAdapter()]);

        var plan = platform.CreatePlan();
        var startInfo = plan.CreateStartInfo(["ps"]);

        Assert.True(plan.IsAvailable);
        Assert.Equal("wslc.exe", startInfo.FileName);
        Assert.Equal(["container", "list"], startInfo.ArgumentList);
        Assert.False(startInfo.Environment.ContainsKey("DOCKER_HOST"));
        Assert.False(startInfo.Environment.ContainsKey("CONTAINER_HOST"));
    }

    [Fact]
    public void DockerCommandRunner_ReturnsUnavailableResultWithoutStartingProcess()
    {
        var runner = new ProcessLocalDockerContainerCommandRunner(
            new ContainerHostCommandPlatform([], new TestHostToolResolver()));

        var result = runner.Run(["ps"], throwOnError: false);

        Assert.Equal(LocalDockerContainerCommandResult.UnavailableExitCode, result.ExitCode);
        Assert.Contains("Docker executable 'docker' is unavailable", result.Error);
    }

    [Fact]
    public async Task DockerCommandRunner_ThrowsStableUnavailableReasonWhenRequested()
    {
        var runner = new ProcessLocalDockerContainerCommandRunner(
            new ContainerHostCommandPlatform([], new TestHostToolResolver()));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync(["ps"], CancellationToken.None));

        Assert.Contains("Docker executable 'docker' is unavailable", exception.Message);
    }

    [Fact]
    public void SqlServerDockerCommandRunner_ReturnsUnavailableResultWithoutStartingProcess()
    {
        var runner = new ProcessLocalSqlServerDockerCommandRunner(
            new ContainerHostCommandPlatform([], new TestHostToolResolver()));

        var result = runner.Run(["ps"], throwOnError: false);

        Assert.Equal(-1, result.ExitCode);
        Assert.Contains("Docker executable 'docker' is unavailable", result.Error);
    }

    [Fact]
    public void RabbitMQDockerCommandRunner_ReturnsUnavailableResultWithoutStartingProcess()
    {
        var runner = new ProcessLocalRabbitMQDockerCommandRunner(
            new ContainerHostCommandPlatform([], new TestHostToolResolver()));

        var result = runner.Run(["ps"], throwOnError: false);

        Assert.Equal(-1, result.ExitCode);
        Assert.Contains("Docker executable 'docker' is unavailable", result.Error);
    }

    [Fact]
    public void ContainerApplicationCommandRunner_ReturnsUnavailableResultForDockerCommand()
    {
        var runner = new ProcessLocalContainerApplicationCommandRunner(
            new ContainerHostCommandPlatform([], new TestHostToolResolver()));

        var result = runner.Run("docker", ["ps"], throwOnError: false);

        Assert.Equal(LocalContainerApplicationCommandResult.UnavailableExitCode, result.ExitCode);
        Assert.Contains("Docker executable 'docker' is unavailable", result.Error);
    }

    [Fact]
    public async Task ContainerApplicationCommandRunner_ThrowsStableUnavailableReasonForDockerCommand()
    {
        var runner = new ProcessLocalContainerApplicationCommandRunner(
            new ContainerHostCommandPlatform([], new TestHostToolResolver()));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            runner.RunAsync("docker", ["ps"], CancellationToken.None));

        Assert.Contains("Docker executable 'docker' is unavailable", exception.Message);
    }

    [Fact]
    public void ContainerApplicationCommandRunner_UsesPodmanUnavailableReasonForPodmanHost()
    {
        var host = new ContainerHostDescriptor(
            "podman:default",
            "Default Podman",
            ContainerHostKind.Podman,
            "unix:///run/user/501/podman/podman.sock");
        var runner = new ProcessLocalContainerApplicationCommandRunner(
            new ContainerHostCommandPlatform(
                [new StaticContainerHostProvider(host)],
                new TestHostToolResolver()));

        var result = runner.Run("docker", ["ps"], throwOnError: false);

        Assert.Equal(LocalContainerApplicationCommandResult.UnavailableExitCode, result.ExitCode);
        Assert.Contains("Podman executable 'podman' is unavailable", result.Error);
    }

    private sealed class TestHostToolResolver(params string[] availableTools) : IHostToolResolver
    {
        private readonly HashSet<string> availableTools = new(
            availableTools,
            StringComparer.OrdinalIgnoreCase);

        public bool IsAvailable(string fileName) => availableTools.Contains(fileName);
    }

    private sealed class StaticContainerHostProvider(ContainerHostDescriptor host) : IContainerHostProvider
    {
        public ContainerHostDescriptor GetDefaultHost() => host;
    }

    private sealed class TestWslContainerCommandAdapter : IContainerHostCommandAdapter
    {
        public bool CanHandle(ContainerHostDescriptor? host) =>
            host?.Kind == ContainerHostKind.WslContainer;

        public string RuntimeName => "WSL Containers";

        public string ResolveExecutable(ContainerHostDescriptor? host) => "wslc.exe";

        public IReadOnlyList<string> AdaptArguments(IReadOnlyList<string> arguments) =>
            arguments.SequenceEqual(["ps"], StringComparer.OrdinalIgnoreCase)
                ? ["container", "list"]
                : arguments;

        public string AdaptOutput(IReadOnlyList<string> arguments, string output) => output;

        public void ConfigureEnvironment(
            System.Diagnostics.ProcessStartInfo startInfo,
            ContainerHostDescriptor? host)
        {
        }
    }
}

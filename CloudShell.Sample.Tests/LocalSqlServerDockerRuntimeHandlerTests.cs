using System.Text.Json;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ResourceModelResource = CloudShell.ResourceModel.Resource;

namespace CloudShell.Sample.Tests;

public sealed class LocalSqlServerDockerRuntimeHandlerTests
{
    [Theory]
    [InlineData("new", "start")]
    [InlineData("renamed", "start")]
    [InlineData("renamed", "stop")]
    [InlineData("renamed", "restart")]
    [InlineData("foreign", "start")]
    [InlineData("foreign-scope", "stop")]
    [InlineData("unlabeled", "restart")]
    [InlineData("conflict", "restart")]
    [InlineData("offline", "start")]
    public async Task GeneratedNames_DiscoverAndVerifyContainers(string scenario, string operation)
    {
        const string id = "application.sql-server:sql";
        using var fixture = new SqlServerRuntimeFixture(id, "Orders SQL", 15434);
        var scope = new CloudShell.Abstractions.ResourceManager.ResourceEnvironmentScope("office", "Production");
        var previous = CloudShell.Abstractions.ResourceManager.ResourceContainerNames.Create(id,
            "Old SQL name", scope.EnvironmentId, "sql-server", instanceId: scope.InstanceId, maxLength: 63);
        var current = CloudShell.Abstractions.ResourceManager.ResourceContainerNames.Create(id,
            "Orders SQL", scope.EnvironmentId, "sql-server", instanceId: scope.InstanceId, maxLength: 63);
        var runner = new RecordingSqlServerDockerCommandRunner
        {
            Discovery = scenario == "offline" ? new(1, "", "offline") : new(0,
                scenario == "new" ? "" : scenario == "conflict" ? previous + "\n" + current : previous, "")
        };
        if (scenario != "new") runner.Enqueue(new(0, scenario == "unlabeled" ? "null" :
            System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["cloudshell.managed"] = "true",
                ["cloudshell.resource.id"] = scenario == "foreign" ? "another-resource" : id,
                ["cloudshell.instance.id"] = scenario == "foreign-scope" ? "another-office" : scope.InstanceId,
                ["cloudshell.environment.id"] = scope.EnvironmentId
            }), ""));
        if (operation is "stop" or "restart")
        {
            runner.Enqueue(new(0, "", ""));
            runner.Enqueue(new(1, "", "No such container"));
        }
        runner.Enqueue(scenario == "new" || operation == "restart" ? new(1, "", "No such container") : new(0, "running", ""));
        var handler = fixture.CreateHandler(runner, null, environmentScope: scope);
        var diagnostics = await handler.ExecuteLifecycleAsync(await fixture.ResolveSqlServerAsync(), new ResourceOperationId(operation));
        if (scenario is "new" or "renamed")
        {
            Assert.Empty(diagnostics);
            var expected = scenario == "new" ? current : previous;
            Assert.All(runner.Commands.Where(command => command.Arguments[0] is "container" or "rm"),
                command => Assert.Equal(expected, command.Arguments[^1]));
            if (scenario == "new" || operation == "restart")
                Assert.Contains(runner.Commands, command => command.JoinedArguments.Contains("run -d --name " + expected));
            else Assert.DoesNotContain(runner.Commands, command => command.Arguments[0] == "run");
        }
        else
        {
            Assert.Single(diagnostics);
            Assert.DoesNotContain(runner.Commands, command => command.Arguments[0] is "run" or "rm" or "start");
        }
    }

    [Fact]
    public async Task ExecuteStart_AttachesHostProvisionedLocalVolume()
    {
        using var fixture = new SqlServerRuntimeFixture("application.sql-server:sql", "sql", 1433, useLocalVolume: true);
        var runner = new RecordingSqlServerDockerCommandRunner();
        runner.Enqueue(new(1, string.Empty, "No such container"));
        var handler = fixture.CreateHandler(runner, "local-volume-test");
        var diagnostics = await handler.ExecuteLifecycleAsync(await fixture.ResolveSqlServerAsync(),
            SqlServerResourceTypeProvider.Operations.Start);
        Assert.Empty(diagnostics);
        Assert.Contains(runner.Commands, command => command.JoinedArguments.Contains(Path.Combine(fixture.ContentRootPath, "local-volumes")));
        Assert.Contains(runner.Commands, command => command.Arguments.Contains("cloudshell.container.role=backing-service"));
        Assert.Single(Directory.GetDirectories(Path.Combine(fixture.ContentRootPath, "local-volumes")));
    }

    [Fact]
    public async Task ExecuteStart_CreatesSqlServerContainerWithStorageBackedBindMount()
    {
        using var fixture = new SqlServerRuntimeFixture(
            "application.sql-server:sql-server",
            "sql-server",
            15434);
        var runner = new RecordingSqlServerDockerCommandRunner();
        runner.Enqueue(new(1, string.Empty, "No such container"));
        var handler = fixture.CreateHandler(
            runner,
            "cloudshell-container-host-sql-server",
            passwordConfigurationKey: "ContainerHost:SqlServer:Password",
            configuration:
                new Dictionary<string, string?>
                {
                    ["ContainerHost:SqlServer:Password"] = "Configured-Passw0rd!"
                });

        var diagnostics = await handler.ExecuteLifecycleAsync(
            await fixture.ResolveSqlServerAsync(),
            SqlServerResourceTypeProvider.Operations.Start);

        Assert.Empty(diagnostics);
        Assert.Equal(
            SqlServerRuntimeStatus.Running,
            handler.GetStatus(await fixture.ResolveSqlServerAsync()));
        var expectedVolumePath = Path.Combine(fixture.ContentRootPath, "Data", "storage", "sql-server");
        Assert.Collection(
            runner.Commands,
            command => Assert.Equal(
                "container inspect --format {{.State.Status}} cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.Equal(
                $"run -d --name cloudshell-container-host-sql-server --label cloudshell.container.role=backing-service -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=Configured-Passw0rd! -p 127.0.0.1:15434:1433 -v {expectedVolumePath}:/var/opt/mssql mcr.microsoft.com/mssql/server:2022-latest",
                command.JoinedArguments));
        Assert.True(Directory.Exists(expectedVolumePath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Readiness_ProjectsStartingAndRejectsConcurrentCommands(bool succeeds)
    {
        using var fixture = new SqlServerRuntimeFixture("application.sql-server:orders", "orders", 15433);
        var runner = new RecordingSqlServerDockerCommandRunner();
        runner.Enqueue(new(0, "running", string.Empty));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = fixture.CreateHandler(runner, "orders", waitUntilReady: true,
            readinessProbe: new RecordingSqlServerReadinessProbe(ready.Task));
        var state = new SqlServerResourceManagerStateProvider(handler);
        var resource = await fixture.ResolveSqlServerAsync();

        var start = handler.ExecuteLifecycleAsync(resource, SqlServerResourceTypeProvider.Operations.Start);
        Assert.Equal(CloudShell.Abstractions.ResourceManager.ResourceState.Starting, state.GetState(resource));
        var overlap = await handler.ExecuteLifecycleAsync(resource, SqlServerResourceTypeProvider.Operations.Restart);
        Assert.Equal("application.sqlServer.lifecycleInProgress", Assert.Single(overlap).Code);
        Assert.Single(runner.Commands);

        if (succeeds)
        {
            ready.SetResult();
            Assert.Empty(await start);
            Assert.Equal(CloudShell.Abstractions.ResourceManager.ResourceState.Running, state.GetState(resource));
        }
        else
        {
            ready.SetException(new TimeoutException());
            Assert.Single(await start);
            Assert.Equal(CloudShell.Abstractions.ResourceManager.ResourceState.Unknown, state.GetState(resource));
        }
    }

    [Fact]
    public async Task ExecuteStart_WaitsUntilReadyWhenConfigured()
    {
        const string resourceId = "application.sql-server:application-topology-sql-server";
        using var fixture = new SqlServerRuntimeFixture(
            resourceId,
            "application-topology-sql-server",
            15433);
        var runner = new RecordingSqlServerDockerCommandRunner();
        var readiness = new RecordingSqlServerReadinessProbe();
        runner.Enqueue(new(0, "exited", string.Empty));
        var handler = fixture.CreateHandler(
            runner,
            "cloudshell-application-topology-sql-server",
            waitUntilReady: true,
            readinessProbe: readiness);

        var diagnostics = await handler.ExecuteLifecycleAsync(
            await fixture.ResolveSqlServerAsync(),
            SqlServerResourceTypeProvider.Operations.Start);

        Assert.Empty(diagnostics);
        Assert.Collection(
            runner.Commands,
            command => Assert.Equal(
                "container inspect --format {{.State.Status}} cloudshell-application-topology-sql-server",
                command.JoinedArguments),
            command => Assert.Equal(
                "start cloudshell-application-topology-sql-server",
                command.JoinedArguments));
        Assert.Equal([resourceId], readiness.ResourceIds);
    }

    [Fact]
    public async Task ExecuteStart_RemovesFailedCreatedContainerAndRetriesTransientMountFailure()
    {
        using var fixture = new SqlServerRuntimeFixture(
            "application.sql-server:sql-server",
            "sql-server",
            15434);
        var runner = new RecordingSqlServerDockerCommandRunner();
        runner.Enqueue(new(1, string.Empty, "No such container"));
        runner.Enqueue(new(
            127,
            string.Empty,
            "error while creating mount source path '/host_mnt/tmp/cloudshell/sql-server': no such file or directory"));
        runner.Enqueue(new(0, string.Empty, string.Empty));
        runner.Enqueue(new(1, string.Empty, "No such container"));
        runner.Enqueue(new(0, "container-id", string.Empty));
        var handler = fixture.CreateHandler(
            runner,
            "cloudshell-container-host-sql-server");

        var diagnostics = await handler.ExecuteLifecycleAsync(
            await fixture.ResolveSqlServerAsync(),
            SqlServerResourceTypeProvider.Operations.Start);

        Assert.Empty(diagnostics);
        Assert.Collection(
            runner.Commands,
            command => Assert.Equal(
                "container inspect --format {{.State.Status}} cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.StartsWith(
                "run -d --name cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.Equal(
                "rm -f cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.Equal(
                "container inspect --format {{.State.Status}} cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.StartsWith(
                "run -d --name cloudshell-container-host-sql-server",
                command.JoinedArguments));
    }

    [Fact]
    public async Task ExecuteRestart_WaitsForDockerRemovalBeforeStartingContainerAgain()
    {
        using var fixture = new SqlServerRuntimeFixture(
            "application.sql-server:sql-server",
            "sql-server",
            15434);
        var runner = new RecordingSqlServerDockerCommandRunner();
        runner.Enqueue(new(0, string.Empty, string.Empty));
        runner.Enqueue(new(0, "removing", string.Empty));
        runner.Enqueue(new(1, string.Empty, "No such container"));
        runner.Enqueue(new(1, string.Empty, "No such container"));
        var handler = fixture.CreateHandler(
            runner,
            "cloudshell-container-host-sql-server");

        var diagnostics = await handler.ExecuteLifecycleAsync(
            await fixture.ResolveSqlServerAsync(),
            SqlServerResourceTypeProvider.Operations.Restart);

        Assert.Empty(diagnostics);
        Assert.Collection(
            runner.Commands,
            command => Assert.Equal(
                "rm -f cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.Equal(
                "container inspect --format {{.State.Status}} cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.Equal(
                "container inspect --format {{.State.Status}} cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.Equal(
                "container inspect --format {{.State.Status}} cloudshell-container-host-sql-server",
                command.JoinedArguments),
            command => Assert.StartsWith(
                "run -d --name cloudshell-container-host-sql-server",
                command.JoinedArguments));
    }

    [Fact]
    public async Task ExecuteLifecycle_IgnoresUnmappedSqlServerResource()
    {
        using var fixture = new SqlServerRuntimeFixture(
            "application.sql-server:sql-server",
            "sql-server",
            15434);
        var runner = new RecordingSqlServerDockerCommandRunner();
        var handler = fixture.CreateHandler(
            runner,
            "cloudshell-container-host-sql-server");
        var resource = fixture.ResolveUnmappedSqlServer();

        var diagnostics = await handler.ExecuteLifecycleAsync(
            resource,
            SqlServerResourceTypeProvider.Operations.Start);

        Assert.Empty(diagnostics);
        Assert.Empty(runner.Commands);
        Assert.Equal(SqlServerRuntimeStatus.Unknown, handler.GetStatus(resource));
    }

    private sealed class SqlServerRuntimeFixture : IDisposable
    {
        private const string StorageResourceId = "cloudshell.storage:local";
        private const string VolumeResourceId = "cloudshell.volume:sql-data";
        private readonly ServiceProvider serviceProvider;
        private readonly string resourceId;

        public SqlServerRuntimeFixture(
            string resourceId,
            string name,
            int port,
            bool useLocalVolume = false)
        {
            this.resourceId = resourceId;
            ContentRootPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(ContentRootPath);
            var services = new ServiceCollection();
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(ContentRootPath));
            services
                .AddInMemoryResourceModelGraph(
                [
                    new ResourceState(
                        "local",
                        StorageResourceTypeProvider.ResourceTypeId,
                        ResourceId: StorageResourceId,
                        ProviderId: StorageResourceTypeProvider.ProviderId,
                        Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [StorageResourceTypeProvider.Attributes.Provider] = "local",
                            [StorageResourceTypeProvider.Attributes.Medium] = "FileSystem",
                            [StorageResourceTypeProvider.Attributes.Location] = "./Data/storage"
                        }),
                    new ResourceState(
                        "sql-data",
                        useLocalVolume ? LocalVolumeResourceTypeProvider.ResourceTypeId : CloudShellVolumeResourceTypeProvider.ResourceTypeId,
                        ResourceId: VolumeResourceId,
                        ProviderId: useLocalVolume ? LocalVolumeResourceTypeProvider.ProviderId : CloudShellVolumeResourceTypeProvider.ProviderId,
                        DependsOn:
                        [
                            ResourceReference.DependsOnResourceId(
                                StorageResourceId,
                                typeId: StorageResourceTypeProvider.ResourceTypeId)
                        ],
                        Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [CloudShellVolumeResourceTypeProvider.Attributes.Provider] = "local",
                            [CloudShellVolumeResourceTypeProvider.Attributes.StorageMedium] = "FileSystem",
                            [CloudShellVolumeResourceTypeProvider.Attributes.SubPath] = "sql-server",
                            [CloudShellVolumeResourceTypeProvider.Attributes.AccessMode] = "ReadWriteOnce",
                            [CloudShellVolumeResourceTypeProvider.Attributes.Persistent] = true
                        }),
                    new ResourceState(
                        name,
                        SqlServerResourceTypeProvider.ResourceTypeId,
                        ResourceId: resourceId,
                        ProviderId: SqlServerResourceTypeProvider.ProviderId,
                        Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                        {
                            [SqlServerResourceTypeProvider.Attributes.EndpointRequests] =
                                ResourceAttributeValue.FromObject(new[]
                                {
                                    new NetworkingEndpointRequestValue(
                                        "tds",
                                        "tcp",
                                        TargetPort: 1433,
                                        Host: "localhost",
                                        Port: port,
                                        Exposure: "Local")
                                })
                        },
                        Capabilities: new Dictionary<ResourceCapabilityId, JsonElement>
                        {
                            [VolumeConsumerCapabilityProvider.CapabilityIdValue] =
                                ResourceDefinitionJson.FromValue(new VolumeConsumerDefinition(
                                [
                                    new(VolumeResourceId, "/var/opt/mssql")
                                ]))
                        })
                ])
                .AddStorageResourceType()
                .AddCloudShellVolumeResourceType()
                .AddSqlServerResourceType()
                .AddResourceModelGraphServices();
            services.AddDirectoryLocalVolumeProvisioner(Path.Combine(ContentRootPath, "local-volumes"));
            serviceProvider = services.BuildServiceProvider();
        }

        public string ContentRootPath { get; }

        public LocalSqlServerDockerRuntimeHandler CreateHandler(
            RecordingSqlServerDockerCommandRunner runner,
            string? containerName,
            string? passwordConfigurationKey = null,
            bool waitUntilReady = false,
            ILocalSqlServerReadinessProbe? readinessProbe = null,
            IReadOnlyDictionary<string, string?>? configuration = null,
            CloudShell.Abstractions.ResourceManager.ResourceEnvironmentScope? environmentScope = null)
        {
            var options = new LocalSqlServerDockerRuntimeOptions();
            void Configure(LocalSqlServerDockerDefinition runtime)
            {
                runtime.PasswordConfigurationKey = passwordConfigurationKey;
                runtime.WaitUntilReady = waitUntilReady;
            }
            if (containerName is null) options.AddServer(resourceId, Configure);
            else options.AddServer(resourceId, containerName, Configure);

            return new(
                runner,
                serviceProvider.GetRequiredService<IServiceScopeFactory>(),
                serviceProvider.GetRequiredService<IHostEnvironment>(),
                new ConfigurationBuilder()
                    .AddInMemoryCollection(configuration ?? new Dictionary<string, string?>())
                    .Build(),
                readinessProbe ?? new NoopLocalSqlServerReadinessProbe(),
                Options.Create(options), localVolumes: serviceProvider.GetRequiredService<DirectoryLocalVolumeProvisioner>(),
                environmentScope: environmentScope);
        }

        public async ValueTask<ResourceModelResource> ResolveSqlServerAsync()
        {
            var resolution = await serviceProvider
                .GetRequiredService<ResourceModelGraphResourceResolver>()
                .ResolveAsync(resourceId);
            return resolution.Target ?? throw new InvalidOperationException("SQL Server was not resolved.");
        }

        public ResourceModelResource ResolveUnmappedSqlServer()
        {
            var resolver = new ResourceResolver(
                [SqlServerResourceTypeProvider.ClassDefinition],
                [new SqlServerResourceTypeProvider().TypeDefinition]);

            return resolver.Resolve(new ResourceState(
                "other-sql",
                SqlServerResourceTypeProvider.ResourceTypeId,
                ResourceId: "application.sql-server:other-sql",
                ProviderId: SqlServerResourceTypeProvider.ProviderId));
        }

        public void Dispose()
        {
            serviceProvider.Dispose();
            if (Directory.Exists(ContentRootPath))
            {
                Directory.Delete(ContentRootPath, recursive: true);
            }
        }
    }

    private sealed class RecordingSqlServerDockerCommandRunner :
        ILocalSqlServerDockerCommandRunner
    {
        private readonly Queue<LocalSqlServerDockerCommandResult> results = [];

        public List<RecordedDockerCommand> Commands { get; } = [];
        public LocalSqlServerDockerCommandResult Discovery { get; init; } = new(0, "", "");

        public void Enqueue(LocalSqlServerDockerCommandResult result) =>
            results.Enqueue(result);

        public LocalSqlServerDockerCommandResult Run(
            IReadOnlyList<string> arguments,
            bool throwOnError = true) =>
            RunCore(arguments, throwOnError);

        public Task<LocalSqlServerDockerCommandResult> RunAsync(
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken,
            bool throwOnError = true,
            TimeSpan? commandTimeout = null) =>
            Task.FromResult(RunCore(arguments, throwOnError, commandTimeout));

        private LocalSqlServerDockerCommandResult RunCore(
            IReadOnlyList<string> arguments,
            bool throwOnError,
            TimeSpan? commandTimeout = null)
        {
            Commands.Add(new(arguments.ToArray(), throwOnError, commandTimeout));
            if (arguments[0] == "ps") return Discovery;
            var result = results.Count == 0
                ? new LocalSqlServerDockerCommandResult(0, string.Empty, string.Empty)
                : results.Dequeue();
            if (throwOnError && result.ExitCode != 0)
            {
                throw new InvalidOperationException(result.Error);
            }

            return result;
        }
    }

    private sealed record RecordedDockerCommand(
        IReadOnlyList<string> Arguments,
        bool ThrowOnError,
        TimeSpan? CommandTimeout)
    {
        public string JoinedArguments => string.Join(' ', Arguments);
    }

    private sealed class RecordingSqlServerReadinessProbe(Task? readiness = null) : ILocalSqlServerReadinessProbe
    {
        public List<string> ResourceIds { get; } = [];

        public Task WaitUntilReadyAsync(
            ResourceModelResource resource,
            CancellationToken cancellationToken)
        {
            ResourceIds.Add(resource.EffectiveResourceId);
            return readiness ?? Task.CompletedTask;
        }
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "CloudShell.SqlServer.Tests";

        public string ContentRootPath { get; set; } = contentRootPath;

        public IFileProvider ContentRootFileProvider { get; set; } = new PhysicalFileProvider(contentRootPath);
    }
}

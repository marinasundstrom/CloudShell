using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using RM = CloudShell.Abstractions.ResourceManager;
using System.Net;
using System.Net.Sockets;
using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceModel;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Tests;

public sealed class ContainerScalingRuntimeTests
{
    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    public async Task IdleHttpAppServesTheFirstRequestAfterHostRestartAndEachSleep()
    {
        using var portReservation = new TcpListener(IPAddress.Loopback, 0);
        portReservation.Start();
        var port = ((IPEndPoint)portReservation.LocalEndpoint).Port;
        portReservation.Stop();
        var graph = new ResourceGraphBuilder();
        var name = $"scale-{Guid.NewGuid():N}";
        graph.AddContainerApplication(name).WithImage("nginx:alpine").WithHttpEndpoint(80, port)
            .WithScalingRules(new(MaxReplicas: 2, IdleSeconds: 1, RequestsPerReplica: 2));
        var provider = new ContainerApplicationResourceTypeProvider();
        var app = new ResourceResolver([ContainerApplicationResourceTypeProvider.ClassDefinition], [provider.TypeDefinition])
            .Resolve(Assert.Single(graph.BuildGraph().Resources, r => r.TypeId == provider.TypeId));
        var runner = new ProcessLocalContainerApplicationCommandRunner(new ContainerHostCommandPlatform([],
            new CloudShell.Abstractions.ResourceManager.PathHostToolResolver()));
        var root = Directory.CreateTempSubdirectory("cloudshell-scale-").FullName;
        IHost BuildHost() => CreateScalingHost(graph, app, name, root);
        try
        {
            await ArmAndShutdownAsync(BuildHost(), app);
            using var restarted = BuildHost();
            await restarted.StartAsync();
            var runtime = restarted.Services.GetRequiredService<ILocalDockerContainerApplicationRuntimeBridge>();
            Assert.Equal(0, runtime.GetDemandReplicaCount(app));
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            Assert.Contains("nginx", await client.GetStringAsync("/"));
            Assert.True(runtime.TryResolveDefinition(app, out var definition));
            var worker = LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, 1);
            var first = await runner.RunAsync("docker", ["inspect", "--format", "{{.Id}}", worker], default);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (true)
            {
                var state = await runner.RunAsync("docker", ["inspect", "--format", "{{.State.Status}}", worker], timeout.Token);
                if (state.Output.Trim() == "exited") break;
                await Task.Delay(100, timeout.Token);
            }
            Assert.Equal(0, runtime.GetDemandReplicaCount(app));
            Assert.Contains("nginx", await client.GetStringAsync("/"));
            var resumed = await runner.RunAsync("docker", ["inspect", "--format", "{{.Id}}", worker], timeout.Token);
            Assert.Equal(first.Output.Trim(), resumed.Output.Trim());

            // Apply the same partial resource template the scaling panel saves.
            var registrations = new ServiceCollection();
            registrations.AddInMemoryResourceModelGraph();
            registrations.AddResourceModelGraphServices();
            registrations.AddNetworkResourceType();
            registrations.AddContainerApplicationResourceType();
            registrations.AddSingleton<ILocalDockerContainerApplicationRuntimeBridge>(runtime);
            registrations.AddBuiltInProviderResourceManagerIntegration();
            await using var services = registrations.BuildServiceProvider();
            var apply = services.GetRequiredService<ResourceModelGraphDefinitionApplyService>();
            var context = new ResourceGraphCommitContext(EnvironmentId: "local", PrincipalId: "operator");
            var initial = await apply.ApplyTemplateAsync(graph.BuildTemplate("api", environmentId: "local"), context);
            Assert.False(initial.HasErrors, string.Join(" ", initial.Diagnostics.Select(d => d.Message)));
            var edit = new ResourceTemplate("Keep two workers warm", [new ResourceDefinition(app.Name, provider.TypeId,
                ResourceId: app.EffectiveResourceId, Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
                { [ContainerApplicationResourceTypeProvider.Attributes.MinReplicas] = 2 })]);
            var saved = await apply.ApplyTemplateAsync(edit, context);
            Assert.False(saved.HasErrors, string.Join(" ", saved.Diagnostics.Select(d => d.Message)));
            using var resizeTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (runtime.GetDemandReplicaCount(app) != 2) await Task.Delay(100, resizeTimeout.Token);
            Assert.Empty(await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Stop));
            await restarted.StopAsync();
            using var afterStop = BuildHost();
            await afterStop.StartAsync();
            Assert.Equal(ContainerApplicationRuntimeStatus.Stopped,
                afterStop.Services.GetRequiredService<ILocalDockerContainerApplicationRuntimeBridge>().GetStatus(app));
            await afterStop.StopAsync();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            await runner.RunAsync("docker", ["network", "rm", name], default, throwOnError: false);
        }
    }
    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    public async Task PublishingOneMessageWakesAnIdleWorkerAfterHostRestart()
    {
        var name = $"queue-scale-{Guid.NewGuid():N}";
        var brokerName = name + "-broker";
        var root = Directory.CreateTempSubdirectory("cloudshell-scale-").FullName;
        var password = Guid.NewGuid().ToString("N");
        var runner = new ProcessLocalContainerApplicationCommandRunner(new ContainerHostCommandPlatform([],
            new RM.PathHostToolResolver()));
        try
        {
            await runner.RunAsync("docker", ["run", "-d", "--rm", "--name", brokerName,
                "-p", "127.0.0.1::15672", "-e", "RABBITMQ_DEFAULT_USER=scaler", "-e", $"RABBITMQ_DEFAULT_PASS={password}",
                "rabbitmq:4.3-management"], default);
            var published = await runner.RunAsync("docker", ["port", brokerName, "15672/tcp"], default);
            var address = new Uri("http://" + published.Output.Trim());
            const string brokerId = "application.rabbitmq:broker";
            var broker = new RM.Resource(brokerId, "broker", "application.rabbitmq", RabbitMQResourceTypeProvider.ProviderId,
                "local", RM.ResourceState.Running, [new("management", "http", RM.ResourceExposureScope.Local, address.Port)],
                "1", DateTimeOffset.UtcNow, [], EndpointNetworkMappings:
                [RM.ResourceEndpointNetworkMapping.ForEndpoint(brokerId, "management", address.AbsoluteUri)]);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            using var client = new HttpClient { BaseAddress = address };
            client.DefaultRequestHeaders.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"scaler:{password}")));
            const string queuePath = "api/queues/%2F/jobs";
            while (true)
            {
                try
                {
                    using var response = await client.PutAsJsonAsync(queuePath, new { durable = true }, timeout.Token);
                    if (response.IsSuccessStatusCode) break;
                }
                catch (HttpRequestException) { }
                await Task.Delay(500, timeout.Token);
            }

            var graph = new ResourceGraphBuilder();
            graph.AddContainerApplication(name).WithImage("nginx:alpine").WithScalingRules(new(
                MaxReplicas: 2, IdleSeconds: 1, MessagesPerReplica: 10, SourceResourceId: brokerId, SourceSelector: "jobs"));
            var provider = new ContainerApplicationResourceTypeProvider();
            var app = new ResourceResolver([ContainerApplicationResourceTypeProvider.ClassDefinition], [provider.TypeDefinition])
                .Resolve(Assert.Single(graph.BuildGraph().Resources, r => r.TypeId == provider.TypeId));
            IHost BuildHost() => CreateScalingHost(graph, app, name, root, services =>
            {
                services.AddSingleton<RM.IResourceManagerStore>(new BrokerStore(broker));
                services.AddSingleton<IRabbitMQBootstrapCredentialProvider, InMemoryRabbitMQBootstrapCredentialProvider>();
                services.AddRabbitMQResourceType();
                services.AddRabbitMQManagementApiAccessReconciler(o => { o.Username = "scaler"; o.Password = password; });
            });
            await ArmAndShutdownAsync(BuildHost(), app);
            using var restarted = BuildHost();
            await restarted.StartAsync();
            var runtime = restarted.Services.GetRequiredService<ILocalDockerContainerApplicationRuntimeBridge>();
            Assert.Equal(0, runtime.GetDemandReplicaCount(app));
            using var sent = await client.PostAsJsonAsync("api/exchanges/%2F/amq.default/publish",
                new { routing_key = "jobs", payload = "one job", payload_encoding = "string", properties = new { } }, timeout.Token);
            sent.EnsureSuccessStatusCode();
            while (runtime.GetDemandReplicaCount(app) == 0) await Task.Delay(200, timeout.Token);
            var running = await runner.RunAsync("docker", ["ps", "-q", "--filter", $"network={name}"], timeout.Token);
            Assert.False(string.IsNullOrWhiteSpace(running.Output));
            using var purged = await client.DeleteAsync(queuePath + "/contents", timeout.Token);
            purged.EnsureSuccessStatusCode();
            while (runtime.GetDemandReplicaCount(app) > 0) await Task.Delay(200, timeout.Token);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            await runner.RunAsync("docker", ["rm", "-f", brokerName], default, throwOnError: false);
            await runner.RunAsync("docker", ["network", "rm", name], default, throwOnError: false);
        }
    }

    private static IHost CreateScalingHost(ResourceGraphBuilder graph, Resource app, string network, string root,
        Action<IServiceCollection>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = root, DisableDefaults = true });
        builder.Configuration["CloudShell:DataDirectory"] = root;
        builder.Services.AddInMemoryResourceModelGraph(graph.BuildGraph().Resources.Select(ResourceState.FromDefinition).ToArray());
        builder.Services.AddResourceModelGraphServices();
        builder.Services.AddNetworkResourceType();
        builder.Services.AddContainerApplicationResourceType();
        builder.Services.AddLocalDockerContainerApplicationRuntime(options =>
            options.AddApplication(app.EffectiveResourceId, "", definition => definition.ContainerNetworkName = network));
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    private static async Task ArmAndShutdownAsync(IHost host, Resource app)
    {
        using (host)
        {
            await host.StartAsync();
            var runtime = host.Services.GetRequiredService<ILocalDockerContainerApplicationRuntimeBridge>();
            var result = await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Start);
            Assert.True(result.Count == 0, string.Join(" ", result.Select(d => d.Message)));
            Assert.Equal(0, runtime.GetDemandReplicaCount(app));
            host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
            // The Control Plane sends a lifecycle stop to host-scoped resources during graceful shutdown.
            Assert.Empty(await runtime.ExecuteLifecycleAsync(app, ContainerApplicationResourceTypeProvider.Operations.Stop));
            await host.StopAsync();
        }
    }

    private sealed class BrokerStore(RM.Resource broker) : RM.IResourceManagerStore
    {
        public RM.Resource? GetResource(string id) => id == broker.Id ? broker : null;
        public IReadOnlyList<RM.IResourceProvider> Providers => [];
        public IReadOnlyList<RM.Resource> GetResources() => [broker];
        public IReadOnlyList<RM.Resource> GetAvailableResources() => [broker];
        public IReadOnlyList<RM.ResourceGroup> GetResourceGroups() => [];
        public IReadOnlyList<RM.ResourceModelDiagnostic> GetResourceModelDiagnostics() => [];
        public RM.ResourceClass? GetResourceTypeClass(string type) => null;
        public IReadOnlyList<RM.Resource> GetChildren(string id) => [];
        public RM.ResourceGroup? GetGroupForResource(string id) => null;
        public bool IsRegistered(string id) => id == broker.Id;
    }

}

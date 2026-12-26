using System.Globalization;
using System.Net;
using System.Net.Sockets;
using CloudShell.Abstractions.Hosting;
using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceManager;
using CloudShell.ControlPlane.ResourceManager.Platform;
using CloudShell.Providers.Traefik;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Tests;

public sealed class PlatformResourceProviderLoadBalancerTests
{
    [Theory]
    [InlineData("new")]
    [InlineData("renamed")]
    [InlineData("legacy")]
    [InlineData("foreign")]
    [InlineData("foreign-environment")]
    [InlineData("unlabeled")]
    [InlineData("conflict")]
    [InlineData("offline")]
    public async Task TraefikRuntime_VerifiesOwnershipBeforeStart(string scenario)
    {
        var directory = CreateTempDirectory();
        var scope = new ResourceEnvironmentScope("office", "Production");
        var resource = CreateResource("load-balancer:public", "Public edge", []);
        var definition = new LoadBalancerResourceDefinition(resource.Id, resource.Name, "traefik");
        var context = new LoadBalancerProviderContext(resource, definition, null, [], new TestResourceManagerStore([resource]));
        var oldName = ResourceContainerNames.Create(resource.Id, "Old edge", scope.EnvironmentId, "ingress", instanceId: scope.InstanceId);
        const string legacy = "cloudshell-load-balancer-public";
        var selected = scenario == "legacy" ? legacy : oldName;
        var labels = new Dictionary<string, string>
        {
            ["cloudshell.managed"] = "true",
            ["cloudshell.resource.id"] = scenario == "foreign" ? "another-resource" : resource.Id,
            ["cloudshell.instance.id"] = scope.InstanceId,
            ["cloudshell.environment.id"] = scenario == "foreign-environment" ? "Development" : scope.EnvironmentId
        };
        var runner = new RecordingTraefikCommands
        {
            Listing = scenario == "offline" ? new(1, "", "offline") : new(0,
                scenario == "new" ? "" : scenario == "conflict" ? legacy + "\n" + oldName : selected, ""),
            Labels = scenario == "unlabeled" ? "null" : System.Text.Json.JsonSerializer.Serialize(labels)
        };
        var provider = new TraefikLoadBalancerProvider(new() { DynamicConfigurationDirectory = directory }, scope, runner);
        try
        {
            if (scenario is "new" or "legacy" or "renamed")
            {
                await provider.StartAsync(context);
                var run = Assert.Single(runner.Commands, command => command[0] == "run");
                var expected = scenario == "new" ? ResourceContainerNames.Create(resource.Id, resource.Name,
                    scope.EnvironmentId, "ingress", instanceId: scope.InstanceId) : selected;
                Assert.Equal(expected, run[Array.IndexOf(run, "--name") + 1]);
                Assert.Contains("cloudshell.resource.id=" + resource.Id, run);
                Assert.Contains("cloudshell.environment.id=Production", run);
                if (scenario == "new") Assert.DoesNotContain(runner.Commands, command => command[0] == "rm");
                else Assert.Contains(runner.Commands, command => command.SequenceEqual(new[] { "rm", "-f", selected }));
            }
            else
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => provider.StartAsync(context));
                await Assert.ThrowsAsync<InvalidOperationException>(() => provider.DeleteAsync(context));
                Assert.DoesNotContain(runner.Commands, command => command[0] is "run" or "rm" or "network");
                Assert.Empty(Directory.GetFiles(directory));
            }
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private sealed class RecordingTraefikCommands : ITraefikContainerCommandRunner
    {
        public TraefikContainerCommandResult Listing { get; init; } = new(0, "", "");
        public string Labels { get; init; } = "null";
        public List<string[]> Commands { get; } = [];
        public Task<TraefikContainerCommandResult> RunAsync(Resource? hostResource,
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Commands.Add(arguments.ToArray());
            return Task.FromResult(arguments[0] == "ps" ? Listing :
                arguments[0] == "container" ? new(0, Labels, "") : new TraefikContainerCommandResult(0, "", ""));
        }
    }

    [Fact]
    public async Task ExecuteActionAsync_AppliesLoadBalancerConfigurationThroughProvider()
    {
        var contentRoot = CreateTempDirectory();
        var outputDirectory = Path.Combine(contentRoot, "traefik");
        var store = new PlatformResourceStore(
            new PlatformResourceOptions
            {
                DefinitionsPath = "platform-resources.json"
            },
            new TestHostEnvironment(contentRoot));
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions(),
            loadBalancerProviders:
            [
                new TraefikLoadBalancerProvider(new TraefikProviderOptions
                {
                    DynamicConfigurationDirectory = outputDirectory
                })
            ]);
        var definition = new LoadBalancerResourceDefinition(
            "load-balancer:public",
            "Public",
            "traefik",
            HostResourceId: "docker:engine",
            Entrypoints:
            [
                new LoadBalancerEntrypoint("web", ResourceEndpointProtocol.Http, 18080),
                new LoadBalancerEntrypoint("postgres", ResourceEndpointProtocol.Tcp, 15432)
            ],
            Routes:
            [
                new LoadBalancerRoute(
                    "web-app",
                    "Web app",
                    LoadBalancerRouteKind.Http,
                    "web",
                    new LoadBalancerRouteMatch("app.local", "/"),
                    new LoadBalancerRouteTarget("application:web", "http")),
                new LoadBalancerRoute(
                    "api",
                    "API",
                    LoadBalancerRouteKind.Http,
                    "web",
                    new LoadBalancerRouteMatch("api.local", "/v1"),
                    new LoadBalancerRouteTarget("application:api", Port: 5000)),
                new LoadBalancerRoute(
                    "postgres",
                    "Postgres",
                    LoadBalancerRouteKind.Tcp,
                    "postgres",
                    new LoadBalancerRouteMatch(Port: 15432),
                    new LoadBalancerRouteTarget("application:postgres", Port: 5432))
            ]);
        await provider.SetupLoadBalancerAsync(
            definition,
            null,
            new TestResourceRegistrationStore([]));
        var loadBalancer = provider.GetResources().Single(resource => resource.Id == "load-balancer:public");
        Assert.Null(loadBalancer.State);
        var resourceManager = new TestResourceManagerStore(
            [
                loadBalancer,
                CreateResource(
                    "docker:engine",
                    "Local Docker",
                    [ResourceEndpoint.FromAddress("engine", "unix:///var/run/docker.sock", "docker")]),
                CreateResource(
                    "application:web",
                    "Web",
                    [ResourceEndpoint.Contract("http", "http", ResourceExposureScope.Network, 8080)],
                    endpointNetworkMappings:
                    [
                        new ResourceEndpointNetworkMapping(
                            "application:web:endpoint-network-mapping:http",
                            "http",
                            new ResourceEndpointReference("application:web", "http"),
                            "http://web.internal:8080",
                            ResourceExposureScope.Network)
                    ]),
                CreateResource(
                    "application:api",
                    "API",
                    [],
                    new Dictionary<string, string>
                    {
                        [ResourceAttributeNames.ContainerReplicas] = "3"
                    }),
                CreateResource(
                    "application:postgres",
                    "Postgres",
                    [ResourceEndpoint.Contract("postgres", "tcp", ResourceExposureScope.Network, 5432)],
                    endpointNetworkMappings:
                    [
                        new ResourceEndpointNetworkMapping(
                            "application:postgres:endpoint-network-mapping:postgres",
                            "postgres",
                            new ResourceEndpointReference("application:postgres", "postgres"),
                            "tcp://postgres.internal:5432",
                            ResourceExposureScope.Network)
                    ])
            ]);
        var context = new ResourceProcedureContext(
            loadBalancer,
            null,
            null,
            new TestResourceRegistrationStore([]),
            resourceManager);

        var result = await provider.ExecuteActionAsync(
            context,
            loadBalancer.ResourceActions.Single(action =>
                action.Id == PlatformResourceProvider.ApplyLoadBalancerConfigurationActionId));

        var config = await File.ReadAllTextAsync(Path.Combine(outputDirectory, "load-balancer-public.dynamic.yml"));
        Assert.Contains("Applied Traefik configuration for 3 route(s)", result.Message);
        Assert.Contains("Host(`app.local`) && PathPrefix(`/`)", config);
        Assert.Contains("url: \"http://web.internal:8080\"", config);
        Assert.Contains("Host(`api.local`) && PathPrefix(`/v1`)", config);
        Assert.Contains("url: \"http://cloudshell-application-api-replica-1:5000\"", config);
        Assert.Contains("url: \"http://cloudshell-application-api-replica-2:5000\"", config);
        Assert.Contains("url: \"http://cloudshell-application-api-replica-3:5000\"", config);
        Assert.Contains("rule: \"HostSNI(`*`)\"", config);
        Assert.Contains("address: \"postgres.internal:5432\"", config);
    }

    [Fact]
    public async Task TraefikWritesOnlyInsideAssignedStateAndOmitsTheDirectoryFromResults()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = root.FullName });
            builder.Configuration["CloudShell:EnvironmentId"] = "test";
            builder.AddCloudShellControlPlane();
            await using var app = builder.Build();
            var storage = app.Services.GetRequiredService<IResourceStorage>();
            var provider = new TraefikLoadBalancerProvider(new() { DynamicConfigurationDirectory = root.FullName },
                storage: storage);
            var resource = CreateResource("load-balancer:public", "Public", []);
            var definition = new LoadBalancerResourceDefinition(resource.Id, resource.Name, "traefik");
            var result = await provider.ApplyAsync(new LoadBalancerProviderContext(resource, definition, null,
                [], new TestResourceManagerStore([resource])));
            Assert.DoesNotContain(root.FullName, result.Message);
            Assert.Empty(root.GetFiles());
            Assert.Single(Directory.GetFiles(storage.GetStateDirectory("traefik"), "*.dynamic.yml"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task TraefikProvider_MaterializesResolvedHttpsCertificate()
    {
        var outputDirectory = CreateTempDirectory();
        var provider = new TraefikLoadBalancerProvider(new TraefikProviderOptions
        {
            DynamicConfigurationDirectory = outputDirectory
        });
        var definition = new LoadBalancerResourceDefinition(
            "load-balancer:public",
            "Public",
            "traefik",
            Entrypoints:
            [
                new(
                    "https",
                    ResourceEndpointProtocol.Https,
                    443,
                    Certificate: new CertificateReference(
                        "secrets-vault:edge",
                        "EdgeTls"))
            ],
            Routes:
            [
                new(
                    "web",
                    "Web",
                    LoadBalancerRouteKind.Http,
                    "https",
                    new LoadBalancerRouteMatch("app.local", "/"),
                    new LoadBalancerRouteTarget("application:web", Port: 80))
            ]);
        var loadBalancer = CreateResource("load-balancer:public", "Public", []);
        var web = CreateResource("application:web", "Web", []);
        var context = new LoadBalancerProviderContext(
            loadBalancer,
            definition,
            HostResource: null,
            Routes:
            [
                new(
                    definition.LoadBalancerRoutes.Single(),
                    web,
                    TargetEndpoint: null)
            ],
            ResourceManager: new TestResourceManagerStore([loadBalancer, web]),
            Certificates:
            [
                new(
                    "https",
                    new CertificateReference("secrets-vault:edge", "EdgeTls"),
                    """
                    -----BEGIN PRIVATE KEY-----
                    private-key
                    -----END PRIVATE KEY-----
                    -----BEGIN CERTIFICATE-----
                    certificate
                    -----END CERTIFICATE-----
                    """,
                    ContentType: "application/x-pem-file")
            ]);

        var result = await provider.ApplyAsync(context);

        var configPath = Path.Combine(outputDirectory, "load-balancer-public.dynamic.yml");
        var certificatePath = Path.Combine(outputDirectory, "certificates", "load-balancer-public-https.crt");
        var keyPath = Path.Combine(outputDirectory, "certificates", "load-balancer-public-https.key");
        var config = await File.ReadAllTextAsync(configPath);
        var certificate = await File.ReadAllTextAsync(certificatePath);
        var key = await File.ReadAllTextAsync(keyPath);
        Assert.Contains("Applied Traefik configuration for 1 route(s)", result.Message);
        Assert.Contains("entryPoints: [\"https\"]", config);
        Assert.Contains("tls: {}", config);
        Assert.Contains("tls:", config);
        Assert.Contains($"certFile: \"{certificatePath}\"", config);
        Assert.Contains($"keyFile: \"{keyPath}\"", config);
        Assert.Contains("BEGIN CERTIFICATE", certificate);
        Assert.DoesNotContain("BEGIN PRIVATE KEY", certificate);
        Assert.Contains("BEGIN PRIVATE KEY", key);
        Assert.DoesNotContain("BEGIN CERTIFICATE", key);
    }

    [Fact]
    public async Task TraefikProvider_RejectsPfxCertificateMaterialization()
    {
        var provider = new TraefikLoadBalancerProvider(new TraefikProviderOptions
        {
            DynamicConfigurationDirectory = CreateTempDirectory()
        });
        var definition = new LoadBalancerResourceDefinition(
            "load-balancer:public",
            "Public",
            "traefik",
            Entrypoints:
            [
                new(
                    "https",
                    ResourceEndpointProtocol.Https,
                    443,
                    Certificate: new CertificateReference("secrets-vault:edge", "EdgeTls"))
            ],
            Routes:
            [
                new(
                    "web",
                    "Web",
                    LoadBalancerRouteKind.Http,
                    "https",
                    new LoadBalancerRouteMatch("app.local"),
                    new LoadBalancerRouteTarget("application:web", Port: 80))
            ]);
        var loadBalancer = CreateResource("load-balancer:public", "Public", []);
        var web = CreateResource("application:web", "Web", []);
        var context = new LoadBalancerProviderContext(
            loadBalancer,
            definition,
            HostResource: null,
            Routes:
            [
                new(
                    definition.LoadBalancerRoutes.Single(),
                    web,
                    TargetEndpoint: null)
            ],
            ResourceManager: new TestResourceManagerStore([loadBalancer, web]),
            Certificates:
            [
                new(
                    "https",
                    new CertificateReference("secrets-vault:edge", "EdgeTls"),
                    "pfx-bytes",
                    ContentType: "application/x-pkcs12")
            ]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.ApplyAsync(context));

        Assert.Contains("PFX/P12", exception.Message);
        Assert.Contains("PEM certificate and private-key blocks", exception.Message);
    }

    [Fact]
    public async Task SetupLoadBalancerAsync_ProjectsEntrypointCertificateReference()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Entrypoints =
            [
                new(
                    "https",
                    ResourceEndpointProtocol.Https,
                    443,
                    Certificate: new CertificateReference(
                        "secrets.vault:edge",
                        "EdgeTls"))
            ],
            Routes =
            [
                new LoadBalancerRoute(
                    "web-app",
                    "Web app",
                    LoadBalancerRouteKind.Http,
                    "https",
                    new LoadBalancerRouteMatch("app.local", "/"),
                    new LoadBalancerRouteTarget("application:web", "http"))
            ]
        };

        await provider.SetupLoadBalancerAsync(
            definition,
            null,
            new TestResourceRegistrationStore([]));

        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var entrypoint = Assert.Single(loadBalancer.ResourceLoadBalancerEntrypoints);
        Assert.Equal("https", entrypoint.Name);
        Assert.Equal(ResourceEndpointProtocol.Https, entrypoint.Protocol);
        Assert.Equal("secrets.vault:edge", entrypoint.Certificate?.VaultResourceId);
        Assert.Equal("EdgeTls", entrypoint.Certificate?.CertificateName);
    }

    [Fact]
    public async Task ExecuteActionAsync_UsesRuntimeReplicaAliasesWhenPresent()
    {
        var store = CreatePlatformStore();
        var runtimeProvider = new TestLoadBalancerRuntimeProvider();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions(),
            loadBalancerProviders: [runtimeProvider]);
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Routes =
            [
                new LoadBalancerRoute(
                    "api",
                    "API",
                    LoadBalancerRouteKind.Http,
                    "web",
                    new LoadBalancerRouteMatch("api.local", "/"),
                    new LoadBalancerRouteTarget("application:api", Port: 5000))
            ]
        };
        var registrations = new TestResourceRegistrationStore([]);
        await provider.SetupLoadBalancerAsync(definition, null, registrations);
        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var resourceManager = new TestResourceManagerStore(
            [
                loadBalancer,
                CreateResource(
                    "docker:engine",
                    "Local Docker",
                    [ResourceEndpoint.FromAddress("engine", "unix:///var/run/docker.sock", "docker")]),
                CreateResource(
                    "application:api",
                    "API",
                    [],
                    new Dictionary<string, string>
                    {
                        [ResourceAttributeNames.ContainerReplicas] = "3"
                    }),
                CreateRuntimeReplicaResource(
                    "application:api",
                    1,
                    "cloudshell-application-api-rev-20260627195949-e6a2eb34-replica-1",
                    "cloudshell-application-api-r1-test0001"),
                CreateRuntimeReplicaResource(
                    "application:api",
                    2,
                    "cloudshell-application-api-rev-20260627195949-e6a2eb34-replica-2",
                    "cloudshell-application-api-r2-test0002"),
                CreateRuntimeReplicaResource(
                    "application:api",
                    3,
                    "cloudshell-application-api-rev-20260627195949-e6a2eb34-replica-3",
                    "cloudshell-application-api-r3-test0003")
            ]);

        var result = await provider.ExecuteActionAsync(
            new ResourceProcedureContext(loadBalancer, null, null, registrations, resourceManager),
            loadBalancer.StartAction!);

        Assert.Equal("Started test load balancer runtime.", result.Message);
        var started = Assert.Single(runtimeProvider.Started);
        var route = Assert.Single(started.Routes);
        Assert.Collection(
            route.ResolvedBackends,
            backend =>
            {
                Assert.Equal("cloudshell-application-api-r1-test0001", backend.Host);
                Assert.Equal(5000, backend.Port);
                Assert.Equal("http", backend.Protocol);
            },
            backend =>
            {
                Assert.Equal("cloudshell-application-api-r2-test0002", backend.Host);
                Assert.Equal(5000, backend.Port);
                Assert.Equal("http", backend.Protocol);
            },
            backend =>
            {
                Assert.Equal("cloudshell-application-api-r3-test0003", backend.Host);
                Assert.Equal(5000, backend.Port);
                Assert.Equal("http", backend.Protocol);
            });
    }

    [Fact]
    public async Task ExecuteActionAsync_StartsAndStopsLoadBalancerRuntimeThroughProvider()
    {
        var store = CreatePlatformStore();
        var runtimeProvider = new TestLoadBalancerRuntimeProvider();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions(),
            loadBalancerProviders: [runtimeProvider]);
        var definition = CreateRuntimeLoadBalancerDefinition();
        var registrations = new TestResourceRegistrationStore([]);
        await provider.SetupLoadBalancerAsync(definition, null, registrations);

        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        Assert.Equal(ResourceState.Stopped, loadBalancer.State);
        Assert.Contains(loadBalancer.ResourceActions, action => action.Id == ResourceActionIds.Start);

        var resourceManager = CreateRuntimeResourceManager(loadBalancer);
        var startResult = await provider.ExecuteActionAsync(
            new ResourceProcedureContext(loadBalancer, null, null, registrations, resourceManager),
            loadBalancer.StartAction!);

        Assert.Equal("Started test load balancer runtime.", startResult.Message);
        var started = Assert.Single(runtimeProvider.Started);
        Assert.Single(started.Routes);
        Assert.Equal(ResourceState.Running, store.GetLoadBalancer(definition.Id)!.RuntimeState);

        loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        Assert.Equal(ResourceState.Running, loadBalancer.State);
        Assert.Contains(loadBalancer.ResourceActions, action => action.Id == ResourceActionIds.Stop);

        var stopResult = await provider.ExecuteActionAsync(
            new ResourceProcedureContext(loadBalancer, null, null, registrations, resourceManager),
            loadBalancer.StopAction!);

        Assert.Equal("Stopped test load balancer runtime.", stopResult.Message);
        Assert.Single(runtimeProvider.Stopped);
        Assert.Equal(ResourceState.Stopped, store.GetLoadBalancer(definition.Id)!.RuntimeState);
    }

    [Fact]
    public async Task ExecuteActionAsync_ResolvesServiceFacadeRouteTargets()
    {
        var store = CreatePlatformStore();
        var runtimeProvider = new TestLoadBalancerRuntimeProvider();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions(),
            loadBalancerProviders: [runtimeProvider]);
        var service = new ServiceResourceDefinition(
            "service:api",
            "API service",
            [new ServiceTarget("application:api-a"), new ServiceTarget("application:api-b")],
            [new ServicePort("http", 8080, 5080, "http")],
            []);
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Routes =
            [
                new LoadBalancerRoute(
                    "service-api",
                    "Service API",
                    LoadBalancerRouteKind.Http,
                    "web",
                    new LoadBalancerRouteMatch("api.local", "/"),
                    new LoadBalancerRouteTarget("service:api", "http"))
            ]
        };
        var registrations = new TestResourceRegistrationStore([]);
        await provider.SetupServiceAsync(service, null, registrations);
        await provider.SetupLoadBalancerAsync(definition, null, registrations);
        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var serviceResource = provider.GetResources().Single(resource => resource.Id == service.Id);
        var resourceManager = new TestResourceManagerStore(
            [
                loadBalancer,
                serviceResource,
                CreateResource(
                    "docker:engine",
                    "Local Docker",
                    [ResourceEndpoint.FromAddress("engine", "unix:///var/run/docker.sock", "docker")]),
                CreateResource(
                    "application:api-a",
                    "API A",
                    [ResourceEndpoint.Contract("http", "http", ResourceExposureScope.Network, 8080)],
                    endpointNetworkMappings:
                    [
                        new ResourceEndpointNetworkMapping(
                            "application:api-a:endpoint-network-mapping:http",
                            "http",
                            new ResourceEndpointReference("application:api-a", "http"),
                            "http://api-a.internal:8080",
                            ResourceExposureScope.Network)
                    ]),
                CreateResource(
                    "application:api-b",
                    "API B",
                    [ResourceEndpoint.Contract("http", "http", ResourceExposureScope.Network, 8080)],
                    endpointNetworkMappings:
                    [
                        new ResourceEndpointNetworkMapping(
                            "application:api-b:endpoint-network-mapping:http",
                            "http",
                            new ResourceEndpointReference("application:api-b", "http"),
                            "http://api-b.internal:8080",
                            ResourceExposureScope.Network)
                    ])
            ]);

        var result = await provider.ExecuteActionAsync(
            new ResourceProcedureContext(loadBalancer, null, null, registrations, resourceManager),
            loadBalancer.StartAction!);

        Assert.Equal("Started test load balancer runtime.", result.Message);
        var started = Assert.Single(runtimeProvider.Started);
        var route = Assert.Single(started.Routes);
        Assert.Equal("service:api", route.TargetResource.Id);
        Assert.Equal(ResourceClass.Service, route.TargetResource.ResourceClass);
        Assert.Equal("http", route.TargetEndpoint?.Name);
        var backends = route.ResolvedBackends
            .OrderBy(backend => backend.Host, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Assert.Collection(
            backends,
            backend =>
            {
                Assert.Equal("api-a.internal", backend.Host);
                Assert.Equal(8080, backend.Port);
                Assert.Equal("http", backend.Protocol);
                Assert.Equal(100, backend.Weight);
            },
            backend =>
            {
                Assert.Equal("api-b.internal", backend.Host);
                Assert.Equal(8080, backend.Port);
                Assert.Equal("http", backend.Protocol);
                Assert.Equal(100, backend.Weight);
            });
    }

    [Fact]
    public async Task SetupLoadBalancerAsync_RejectsRouteWithMissingEntrypoint()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Entrypoints = [],
            Routes =
            [
                CreateRuntimeLoadBalancerDefinition().LoadBalancerRoutes.Single()
            ]
        };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.SetupLoadBalancerAsync(
                definition,
                null,
                new TestResourceRegistrationStore([])));

        Assert.Contains("references entrypoint 'web'", exception.Message);
        Assert.Null(store.GetLoadBalancer(definition.Id));
    }

    [Fact]
    public async Task SetupLoadBalancerAsync_RejectsDuplicateEntrypointNames()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Entrypoints =
            [
                new LoadBalancerEntrypoint("web", ResourceEndpointProtocol.Http, 8080),
                new LoadBalancerEntrypoint(" WEB ", ResourceEndpointProtocol.Http, 8081)
            ]
        };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.SetupLoadBalancerAsync(
                definition,
                null,
                new TestResourceRegistrationStore([])));

        Assert.Contains("multiple entrypoints named 'web'", exception.Message);
        Assert.Null(store.GetLoadBalancer(definition.Id));
    }

    [Fact]
    public async Task SetupLoadBalancerAsync_RejectsDuplicateRouteIds()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var route = CreateRuntimeLoadBalancerDefinition().LoadBalancerRoutes.Single();
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Routes =
            [
                route,
                route with
                {
                    Id = " WEB-APP ",
                    Name = "Other route",
                    Match = new LoadBalancerRouteMatch("other.local", "/"),
                    Target = new LoadBalancerRouteTarget("application:other", "http")
                }
            ]
        };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.SetupLoadBalancerAsync(
                definition,
                null,
                new TestResourceRegistrationStore([])));

        Assert.Contains("multiple routes with id 'web-app'", exception.Message);
        Assert.Null(store.GetLoadBalancer(definition.Id));
    }

    [Fact]
    public async Task SetupLoadBalancerAsync_RejectsDuplicateRouteMatches()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var route = CreateRuntimeLoadBalancerDefinition().LoadBalancerRoutes.Single();
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Routes =
            [
                route,
                route with
                {
                    Id = "web-app-copy",
                    Name = "Web app copy",
                    Target = new LoadBalancerRouteTarget("application:web-copy", "http")
                }
            ]
        };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.SetupLoadBalancerAsync(
                definition,
                null,
                new TestResourceRegistrationStore([])));

        Assert.Contains("conflicting route match", exception.Message);
        Assert.Contains("web-app", exception.Message);
        Assert.Contains("web-app-copy", exception.Message);
        Assert.Null(store.GetLoadBalancer(definition.Id));
    }

    [Fact]
    public async Task SetupLoadBalancerAsync_RejectsDuplicateHostPortEntrypoints()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Entrypoints =
            [
                new LoadBalancerEntrypoint("http", ResourceEndpointProtocol.Http, 18082),
                new LoadBalancerEntrypoint("https", ResourceEndpointProtocol.Https, 18082)
            ],
            Routes = []
        };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.SetupLoadBalancerAsync(
                definition,
                null,
                new TestResourceRegistrationStore([])));

        Assert.Contains("conflicting endpoint assignment", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("localhost:18082", exception.Message, StringComparison.Ordinal);
        Assert.Null(store.GetLoadBalancer(definition.Id));
    }

    [Fact]
    public async Task SetupLoadBalancerAsync_RejectsOccupiedHostPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Entrypoints = [new LoadBalancerEntrypoint("web", ResourceEndpointProtocol.Http, port)],
            Routes = []
        };

        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                provider.SetupLoadBalancerAsync(
                    definition,
                    null,
                    new TestResourceRegistrationStore([])));

            Assert.Contains("address is already in use", exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains($"http://localhost:{port}", exception.Message, StringComparison.Ordinal);
            Assert.Null(store.GetLoadBalancer(definition.Id));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task GetActionUnavailableReasonAsync_ReturnsMissingProviderReasonForApply()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(store, new PlatformResourceOptions());
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Provider = "missing-provider"
        };
        var registrations = new TestResourceRegistrationStore([]);
        await provider.SetupLoadBalancerAsync(definition, null, registrations);
        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var resourceManager = CreateRuntimeResourceManager(loadBalancer);

        var reason = await ((IResourceActionAvailabilityProvider)provider).GetActionUnavailableReasonAsync(
            new ResourceProcedureContext(loadBalancer, null, null, registrations, resourceManager),
            loadBalancer.ResourceActions.Single(action => action.Id == PlatformResourceProvider.ApplyLoadBalancerConfigurationActionId));

        Assert.Equal(
            "No activated load balancer provider can apply provider 'missing-provider' for resource 'load-balancer:runtime'.",
            reason);
    }

    [Fact]
    public async Task GetActionUnavailableReasonAsync_ReturnsRouteConflictReasonForApply()
    {
        var store = CreatePlatformStore();
        var runtimeProvider = new TestLoadBalancerRuntimeProvider();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions(),
            loadBalancerProviders: [runtimeProvider]);
        var definition = CreateRuntimeLoadBalancerDefinition() with
        {
            Routes =
            [
                new LoadBalancerRoute(
                    "web-app",
                    "Web app",
                    LoadBalancerRouteKind.Http,
                    "web",
                    new LoadBalancerRouteMatch("app.local", "/"),
                    new LoadBalancerRouteTarget("application:web", "http")),
                new LoadBalancerRoute(
                    "web-copy",
                    "Web copy",
                    LoadBalancerRouteKind.Http,
                    "web",
                    new LoadBalancerRouteMatch("app.local", "/"),
                    new LoadBalancerRouteTarget("application:web", "http"))
            ]
        };
        store.SaveLoadBalancer(definition, persist: false);
        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var resourceManager = CreateRuntimeResourceManager(loadBalancer);

        var reason = await ((IResourceActionAvailabilityProvider)provider).GetActionUnavailableReasonAsync(
            new ResourceProcedureContext(loadBalancer, null, null, new TestResourceRegistrationStore([]), resourceManager),
            loadBalancer.ResourceActions.Single(action => action.Id == PlatformResourceProvider.ApplyLoadBalancerConfigurationActionId));

        Assert.Equal(
            "Load balancer resource 'load-balancer:runtime' has conflicting route match 'Http:web:app.local:/' on routes: web-app, web-copy.",
            reason);
    }

    [Fact]
    public async Task GetActionUnavailableReasonAsync_ReturnsRouteResolutionReasonForApply()
    {
        var store = CreatePlatformStore();
        var runtimeProvider = new TestLoadBalancerRuntimeProvider();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions(),
            loadBalancerProviders: [runtimeProvider]);
        var definition = CreateRuntimeLoadBalancerDefinition();
        var registrations = new TestResourceRegistrationStore([]);
        await provider.SetupLoadBalancerAsync(definition, null, registrations);
        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var resourceManager = new TestResourceManagerStore([loadBalancer]);

        var reason = await ((IResourceActionAvailabilityProvider)provider).GetActionUnavailableReasonAsync(
            new ResourceProcedureContext(loadBalancer, null, null, registrations, resourceManager),
            loadBalancer.ResourceActions.Single(action => action.Id == PlatformResourceProvider.ApplyLoadBalancerConfigurationActionId));

        Assert.Equal(
            "Load balancer resource 'load-balancer:runtime' host resource 'docker:engine' could not be found.",
            reason);
    }

    [Fact]
    public async Task DeleteAsync_CleansLoadBalancerRuntimeBeforeRemovingRegistration()
    {
        var store = CreatePlatformStore();
        var runtimeProvider = new TestLoadBalancerRuntimeProvider();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions(),
            loadBalancerProviders: [runtimeProvider]);
        var definition = CreateRuntimeLoadBalancerDefinition();
        var registrations = new TestResourceRegistrationStore([]);
        await provider.SetupLoadBalancerAsync(definition, null, registrations);
        var loadBalancer = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var resourceManager = CreateRuntimeResourceManager(loadBalancer);

        var result = await provider.DeleteAsync(
            new ResourceProcedureContext(loadBalancer, null, null, registrations, resourceManager));

        Assert.Contains("Deleted test load balancer runtime.", result.Message);
        Assert.Null(store.GetLoadBalancer(definition.Id));
        Assert.Null(registrations.GetRegistration(definition.Id));
        Assert.Single(runtimeProvider.Deleted);
    }

    [Fact]
    public async Task DeleteAsync_RejectsVolumeUsedByResource()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions());
        var registrations = new TestResourceRegistrationStore([]);
        var definition = new VolumeResourceDefinition("volume:data", "Data");
        await provider.SetupVolumeAsync(definition, null, registrations);
        var volume = provider.GetResources().Single(resource => resource.Id == definition.Id);
        var app = CreateResource(
            "application:api",
            "API",
            [],
            dependsOn: [volume.Id]);
        var resourceManager = new TestResourceManagerStore([volume, app]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.DeleteAsync(
                new ResourceProcedureContext(volume, null, null, registrations, resourceManager)));

        Assert.Contains("cannot be deleted because it is used by: API", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(store.GetVolume(definition.Id));
        Assert.NotNull(registrations.GetRegistration(definition.Id));
    }

    [Fact]
    public async Task DeleteAsync_RejectsStorageOwningVolumes()
    {
        var store = CreatePlatformStore();
        var provider = new PlatformResourceProvider(
            store,
            new PlatformResourceOptions());
        var registrations = new TestResourceRegistrationStore([]);
        var storage = new StorageResourceDefinition(
            "storage:local",
            "Storage",
            StorageProviderNames.LocalStorage,
            StorageMedia.FileSystem,
            "./storage");
        var volume = new VolumeResourceDefinition(
            "volume:data",
            "Data",
            "local",
            StorageResourceId: storage.Id,
            SubPath: "data");
        await provider.SetupStorageAsync(storage, null, registrations);
        await provider.SetupVolumeAsync(volume, null, registrations);
        var storageResource = provider.GetResources().Single(resource => resource.Id == storage.Id);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            provider.DeleteAsync(
                new ResourceProcedureContext(storageResource, null, null, registrations, null)));

        Assert.Contains("cannot be deleted because it owns volumes: Data", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(store.GetStorage(storage.Id));
        Assert.NotNull(store.GetVolume(volume.Id));
        Assert.NotNull(registrations.GetRegistration(storage.Id));
    }

    private static Resource CreateResource(
        string id,
        string name,
        IReadOnlyList<ResourceEndpoint> endpoints,
        IReadOnlyDictionary<string, string>? attributes = null,
        IReadOnlyList<string>? dependsOn = null,
        ResourceClass resourceClass = ResourceClass.Generic,
        IReadOnlyList<ResourceEndpointNetworkMapping>? endpointNetworkMappings = null) =>
        new(
            id,
            name,
            "Test",
            "Test",
            "test",
            ResourceState.Running,
            endpoints,
            "test",
            DateTimeOffset.UtcNow,
            dependsOn ?? [],
            ResourceClass: resourceClass,
            Attributes: attributes,
            EndpointNetworkMappings: endpointNetworkMappings);

    private static Resource CreateRuntimeReplicaResource(
        string ownerResourceId,
        int replica,
        string containerName,
        string networkAlias) =>
        new(
            $"runtime-container:application-api:replica-{replica.ToString(CultureInfo.InvariantCulture)}",
            $"Replica {replica.ToString(CultureInfo.InvariantCulture)}",
            "runtime.container",
            "Test",
            "test",
            ResourceState.Running,
            [],
            "test",
            DateTimeOffset.UtcNow,
            [],
            ParentResourceId: ownerResourceId,
            TypeId: "runtime.container",
            ResourceClass: ResourceClass.Infrastructure,
            Attributes: new Dictionary<string, string>
            {
                [ResourceAttributeNames.DeploymentServiceId] = "cloudshell-application-api",
                [ResourceAttributeNames.RuntimeKind] = "containerReplica",
                [ResourceAttributeNames.RuntimeContainerName] = containerName,
                [ResourceAttributeNames.RuntimeNetworkAlias] = networkAlias,
                [ResourceAttributeNames.RuntimeReplicaOrdinal] = replica.ToString(CultureInfo.InvariantCulture),
                [ResourceAttributeNames.RuntimeReplicaCount] = "3"
            },
            ManagementMode: ResourceManagementMode.RuntimeManaged,
            Visibility: ResourceVisibility.Hidden,
            OwnerResourceId: ownerResourceId);

    private static PlatformResourceStore CreatePlatformStore()
    {
        var contentRoot = CreateTempDirectory();
        return new PlatformResourceStore(
            new PlatformResourceOptions
            {
                DefinitionsPath = "platform-resources.json"
            },
            new TestHostEnvironment(contentRoot));
    }

    private static LoadBalancerResourceDefinition CreateRuntimeLoadBalancerDefinition() =>
        new(
            "load-balancer:runtime",
            "Runtime",
            "test-runtime",
            HostResourceId: "docker:engine",
            Entrypoints: [new LoadBalancerEntrypoint("web", ResourceEndpointProtocol.Http, 8080)],
            Routes:
            [
                new LoadBalancerRoute(
                    "web-app",
                    "Web app",
                    LoadBalancerRouteKind.Http,
                    "web",
                    new LoadBalancerRouteMatch("app.local", "/"),
                    new LoadBalancerRouteTarget("application:web", "http"))
            ]);

    private static IResourceManagerStore CreateRuntimeResourceManager(Resource loadBalancer) =>
        new TestResourceManagerStore(
            [
                loadBalancer,
                CreateResource(
                    "docker:engine",
                    "Local Docker",
                    [ResourceEndpoint.FromAddress("engine", "unix:///var/run/docker.sock", "docker")]),
                CreateResource(
                    "application:web",
                    "Web",
                    [ResourceEndpoint.Contract("http", "http", ResourceExposureScope.Network, 8080)],
                    endpointNetworkMappings:
                    [
                        new ResourceEndpointNetworkMapping(
                            "application:web:endpoint-network-mapping:http",
                            "http",
                            new ResourceEndpointReference("application:web", "http"),
                            "http://web.internal:8080",
                            ResourceExposureScope.Network)
                    ])
            ]);

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"cloudshell-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class TestResourceManagerStore(IReadOnlyList<Resource> resources) : IResourceManagerStore
    {
        public IReadOnlyList<IResourceProvider> Providers => [];

        public IReadOnlyList<ResourceGroup> GetResourceGroups() => [];

        public IReadOnlyList<Resource> GetAvailableResources() => resources;

        public IReadOnlyList<Resource> GetResources() => resources;

        public IReadOnlyList<ResourceModelDiagnostic> GetResourceModelDiagnostics() => [];

        public ResourceClass? GetResourceTypeClass(string resourceType) => null;

        public Resource? GetResource(string id) =>
            resources.FirstOrDefault(resource => string.Equals(resource.Id, id, StringComparison.OrdinalIgnoreCase));

        public IReadOnlyList<Resource> GetChildren(string resourceId) => [];

        public ResourceGroup? GetGroupForResource(string resourceId) => null;

        public bool IsRegistered(string resourceId) => GetResource(resourceId) is not null;
    }

    private sealed class TestResourceRegistrationStore(IReadOnlyList<ResourceRegistration> registrations) :
        IResourceRegistrationStore
    {
        private readonly Dictionary<string, ResourceRegistration> _registrations = registrations.ToDictionary(
            registration => registration.ResourceId,
            StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<ResourceRegistration> GetRegistrations() => _registrations.Values.ToArray();

        public ResourceRegistration? GetRegistration(string resourceId) =>
            _registrations.GetValueOrDefault(resourceId);

        public Task RegisterAsync(
            string providerId,
            string resourceId,
            string? resourceGroupId = null,
            IReadOnlyList<string>? dependsOn = null,
            CancellationToken cancellationToken = default)
        {
            _registrations[resourceId] = new ResourceRegistration(
                resourceId,
                providerId,
                resourceGroupId,
                DateTimeOffset.UtcNow,
                dependsOn ?? []);
            return Task.CompletedTask;
        }

        public Task RemoveAsync(
            string resourceId,
            CancellationToken cancellationToken = default)
        {
            _registrations.Remove(resourceId);
            return Task.CompletedTask;
        }

        public Task AssignToGroupAsync(
            string resourceId,
            string? resourceGroupId,
            IReadOnlyList<string>? dependsOn = null,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task SetDependenciesAsync(
            string resourceId,
            IReadOnlyList<string> dependsOn,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class TestHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;

        public string ApplicationName { get; set; } = "CloudShell.Tests";

        public string ContentRootPath { get; set; } = contentRootPath;

        public IFileProvider ContentRootFileProvider { get; set; } =
            new PhysicalFileProvider(contentRootPath);
    }

    private sealed class TestLoadBalancerRuntimeProvider : ILoadBalancerRuntimeProvider
    {
        public List<LoadBalancerProviderContext> Started { get; } = [];

        public List<LoadBalancerProviderContext> Stopped { get; } = [];

        public List<LoadBalancerProviderContext> Deleted { get; } = [];

        public string ProviderName => "test-runtime";

        public bool CanApply(LoadBalancerProviderContext context) => true;

        public bool CanManageRuntime(LoadBalancerResourceDefinition definition) => true;

        public Task<ResourceProcedureResult> ApplyAsync(
            LoadBalancerProviderContext context,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ResourceProcedureResult.Completed("Applied test load balancer configuration."));

        public Task<ResourceProcedureResult> StartAsync(
            LoadBalancerProviderContext context,
            CancellationToken cancellationToken = default)
        {
            Started.Add(context);
            return Task.FromResult(ResourceProcedureResult.Completed("Started test load balancer runtime."));
        }

        public Task<ResourceProcedureResult> StopAsync(
            LoadBalancerProviderContext context,
            CancellationToken cancellationToken = default)
        {
            Stopped.Add(context);
            return Task.FromResult(ResourceProcedureResult.Completed("Stopped test load balancer runtime."));
        }

        public Task<ResourceProcedureResult> DeleteAsync(
            LoadBalancerProviderContext context,
            CancellationToken cancellationToken = default)
        {
            Deleted.Add(context);
            return Task.FromResult(ResourceProcedureResult.Completed("Deleted test load balancer runtime."));
        }
    }
}

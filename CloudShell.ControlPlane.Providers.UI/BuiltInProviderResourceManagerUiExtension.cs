using CloudShell.Abstractions.Extensions;
using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.Providers.UI.BlobStorage;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.Hosting.ResourceManager;
using CoreShell;
using CoreShell.Blazor;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ContainerAppPages = CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;
using ConfigurationPages = CloudShell.ControlPlane.Providers.UI.Configuration.Pages;
using DeviceRegistryPages = CloudShell.ControlPlane.Providers.UI.DeviceRegistry.Pages;
using EventBrokerPages = CloudShell.ControlPlane.Providers.UI.EventBroker.Pages;
using RabbitMQPages = CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;
using SharedPages = CloudShell.ControlPlane.Providers.UI.Shared.Pages;
using SqlServerPages = CloudShell.ControlPlane.Providers.UI.SqlServer.Pages;
using ResourceManagerResourceClass = CloudShell.Abstractions.ResourceManager.ResourceClass;

namespace CloudShell.ControlPlane.Providers.UI;

public sealed class BuiltInProviderResourceManagerUiOptions
{
    public bool EnableHostRunApplicationResourceTypes { get; set; } = true;
}

public sealed class BuiltInProviderResourceManagerUiExtension(
    BuiltInProviderResourceManagerUiOptions? options = null) : ICloudShellExtension
{
    private readonly BuiltInProviderResourceManagerUiOptions _options =
        options ?? new BuiltInProviderResourceManagerUiOptions();

    public CloudShellExtensionManifest Manifest => new(
        "cloudshell.control-plane.providers.resource-manager-ui",
        "Control Plane Providers Resource Manager UI",
        "Adds Resource Manager UI support for built-in provider resource types.",
        "0.1.0",
        [
            "resource-ui.application.executable",
            "resource-ui.application.dotnet-app",
            "resource-ui.application.javascript-app",
            "resource-ui.application.java-app",
            "resource-ui.application.go-app",
            "resource-ui.application.python-app",
            "resource-ui.application.sql-server",
            "resource-ui.application.rabbitmq",
            "resource-ui.application.container-app",
            "resource-ui.service.event-broker",
            "resource-ui.storage.blob-container",
            "resource-ui.service.device-registry"
        ],
        ["resource-manager.resources"]);

    public void Configure(ICloudShellExtensionBuilder builder)
    {
        builder.Services.AddBlobStorageConnections();
        builder.Services.TryAddScoped<IResourceDeploymentManager, EmptyResourceDeploymentManager>();
        builder.Services.TryAddScoped<IResourceReplicaSlotStateManager, EmptyResourceReplicaSlotStateManager>();
        builder.Services.TryAddSingleton<IRabbitMQBrokerTopologyProvider, NoopRabbitMQBrokerTopologyProvider>();
        builder.Services.TryAddSingleton<IRabbitMQBrokerDashboardProvider, NoopRabbitMQBrokerDashboardProvider>();

        builder.AddCoreShellModule(CoreShellModuleId.Create("cloudshell.container-app.operations"), module =>
            module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Widgets)
                .AddSection<ContainerAppPages.ContainerCapacityWidget>(
                    CoreShellSectionId.Create(OperationsWorkspaceIds.Widgets, "container-capacity"), "Capacity", 15,
                    new Dictionary<string, string>
                    {
                        [OperationsWorkspaceIds.Icon] = "scale",
                        [OperationsWorkspaceIds.Scope] = "resource",
                        [OperationsWorkspaceIds.ResourceType] = ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                        [OperationsWorkspaceIds.DefaultWidget] = "true"
                    }));

        builder.AddCoreShellModule(CoreShellModuleId.Create("cloudshell.rabbitmq.operations"), module =>
            module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Widgets)
                .AddSection<RabbitMQPages.RabbitMQOverviewWidget>(
                    CoreShellSectionId.Create(OperationsWorkspaceIds.Widgets, "rabbitmq-counters"), "RabbitMQ", 25,
                    new Dictionary<string, string>
                    {
                        [OperationsWorkspaceIds.Icon] = "broker",
                        [OperationsWorkspaceIds.Scope] = "resource",
                        [OperationsWorkspaceIds.ResourceType] = RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                        [OperationsWorkspaceIds.DefaultWidget] = "true",
                        ["operations.wide"] = "true"
                    }));

        builder.AddCoreShellModule(CoreShellModuleId.Create("cloudshell.sql-server.operations"), module =>
            module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Widgets)
                .AddSection<SqlServerPages.SqlServerOverviewWidget>(
                    CoreShellSectionId.Create(OperationsWorkspaceIds.Widgets, "sql-server-databases"), "Databases", 25,
                    new Dictionary<string, string>
                    {
                        [OperationsWorkspaceIds.Icon] = "databases",
                        [OperationsWorkspaceIds.Scope] = "resource",
                        [OperationsWorkspaceIds.ResourceType] = SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                        [OperationsWorkspaceIds.DefaultWidget] = "true"
                    }));

        builder.AddCoreShellModule(CoreShellModuleId.Create("cloudshell.device-registry.operations"), module =>
            module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Widgets)
                .AddSection<DeviceRegistryPages.DeviceRegistryOverviewWidget>(
                    CoreShellSectionId.Create(OperationsWorkspaceIds.Widgets, "registry-devices"), "Devices", 25,
                    new Dictionary<string, string>
                    {
                        [OperationsWorkspaceIds.Icon] = "devices",
                        [OperationsWorkspaceIds.Scope] = "resource",
                        [OperationsWorkspaceIds.ResourceType] = DeviceRegistryResourceTypeProvider.ResourceTypeId.ToString(),
                        [OperationsWorkspaceIds.DefaultWidget] = "true"
                    }));

        builder.AddCoreShellModule(CoreShellModuleId.Create("cloudshell.event-broker.operations"), module =>
            module.ExtendSections(OperationsWorkspaceIds.Page, OperationsWorkspaceIds.Widgets)
                .AddSection<EventBrokerPages.EventBrokerOverviewWidget>(
                    CoreShellSectionId.Create(OperationsWorkspaceIds.Widgets, "event-broker-streams"), "Streams", 25,
                    new Dictionary<string, string>
                    {
                        [OperationsWorkspaceIds.Icon] = "queue",
                        [OperationsWorkspaceIds.Scope] = "resource",
                        [OperationsWorkspaceIds.ResourceType] = EventBrokerResourceTypeProvider.ResourceTypeId.ToString(),
                        [OperationsWorkspaceIds.DefaultWidget] = "false"
                    }));

        var resourceTypes = builder;
        if (_options.EnableHostRunApplicationResourceTypes)
        {
            resourceTypes = resourceTypes
                .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                ExecutableApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                "Executable application",
                "Register an executable on the Control Plane host.",
                "application",
                20,
                resourceClass: ResourceManagerResourceClass.Executable)
            .AddResourceType<ApplicationArtifactResourceEditor, ApplicationArtifactResourceEditor>(
                AspNetCoreProjectResourceTypeProvider.ResourceTypeId.ToString(),
                ".NET App",
                "Create an application resource from an uploaded .NET application package.",
                "web",
                21,
                probeOptions: new ResourceTypeProbeOptions(
                    [
                        new ResourceHealthCheck(
                            "/healthz",
                            EndpointName: "http",
                            Name: "health",
                            Source: ResourceProbeSource.ForHttp("/healthz", "http")),
                        new ResourceHealthCheck(
                            "/alive",
                            ResourceProbeType.Liveness,
                            "http",
                            "liveness",
                            Source: ResourceProbeSource.ForHttp("/alive", "http"))
                    ]),
                resourceClass: ResourceManagerResourceClass.Project)
            .AddResourceType<ApplicationArtifactResourceEditor, ApplicationArtifactResourceEditor>(
                JavaScriptAppResourceTypeProvider.ResourceTypeId.ToString(),
                "JavaScript App",
                "Create an application resource from an uploaded JavaScript application package.",
                "javascript",
                22,
                probeOptions: new ResourceTypeProbeOptions(
                    [
                        new ResourceHealthCheck(
                            "/healthz",
                            EndpointName: "http",
                            Name: "health",
                            Source: ResourceProbeSource.ForHttp("/healthz", "http")),
                        new ResourceHealthCheck(
                            "/alive",
                            ResourceProbeType.Liveness,
                            "http",
                            "liveness",
                            Source: ResourceProbeSource.ForHttp("/alive", "http"))
                    ]),
                resourceClass: ResourceManagerResourceClass.Project)
            .AddResourceType<ApplicationArtifactResourceEditor, ApplicationArtifactResourceEditor>(
                JavaAppResourceTypeProvider.ResourceTypeId.ToString(),
                "Java App",
                "Create an application resource from an uploaded Java application package.",
                "application",
                23,
                probeOptions: new ResourceTypeProbeOptions(
                    [
                        new ResourceHealthCheck(
                            "/healthz",
                            EndpointName: "http",
                            Name: "health",
                            Source: ResourceProbeSource.ForHttp("/healthz", "http")),
                        new ResourceHealthCheck(
                            "/alive",
                            ResourceProbeType.Liveness,
                            "http",
                            "liveness",
                            Source: ResourceProbeSource.ForHttp("/alive", "http"))
                    ]),
                resourceClass: ResourceManagerResourceClass.Project)
            .AddResourceType<ApplicationArtifactResourceEditor, ApplicationArtifactResourceEditor>(
                GoAppResourceTypeProvider.ResourceTypeId.ToString(),
                "Go App",
                "Create an application resource from an uploaded Go application package.",
                "application",
                24,
                probeOptions: new ResourceTypeProbeOptions(
                    [
                        new ResourceHealthCheck(
                            "/healthz",
                            EndpointName: "http",
                            Name: "health",
                            Source: ResourceProbeSource.ForHttp("/healthz", "http")),
                        new ResourceHealthCheck(
                            "/alive",
                            ResourceProbeType.Liveness,
                            "http",
                            "liveness",
                            Source: ResourceProbeSource.ForHttp("/alive", "http"))
                    ]),
                resourceClass: ResourceManagerResourceClass.Project)
            .AddResourceType<ApplicationArtifactResourceEditor, ApplicationArtifactResourceEditor>(
                PythonAppResourceTypeProvider.ResourceTypeId.ToString(),
                "Python App",
                "Create an application resource from an uploaded Python application package.",
                "application",
                25,
                probeOptions: new ResourceTypeProbeOptions(
                    [
                        new ResourceHealthCheck(
                            "/healthz",
                            EndpointName: "http",
                            Name: "health",
                            Source: ResourceProbeSource.ForHttp("/healthz", "http")),
                        new ResourceHealthCheck(
                            "/alive",
                            ResourceProbeType.Liveness,
                            "http",
                            "liveness",
                            Source: ResourceProbeSource.ForHttp("/alive", "http"))
                    ]),
                resourceClass: ResourceManagerResourceClass.Project);

            resourceTypes
                .AddResourceTypeEndpoint(
                    AspNetCoreProjectResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourceEndpointDescriptor.Http(defaultAssignment: ResourceEndpointAssignment.Auto))
                .AddResourceTypeEndpoint(
                    JavaScriptAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourceEndpointDescriptor.Http(defaultAssignment: ResourceEndpointAssignment.Auto))
                .AddResourceTypeEndpoint(
                    JavaAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourceEndpointDescriptor.Http(defaultAssignment: ResourceEndpointAssignment.Auto))
                .AddResourceTypeEndpoint(
                    GoAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourceEndpointDescriptor.Http(defaultAssignment: ResourceEndpointAssignment.Auto))
                .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                    ExecutableApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Configuration,
                    "Configuration",
                    20,
                    groupTitle: ResourceTabGroupTitles.General)
                .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                    AspNetCoreProjectResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Configuration,
                    "Configuration",
                    20,
                    groupTitle: ResourceTabGroupTitles.General)
                .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                    JavaScriptAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Configuration,
                    "Configuration",
                    20,
                    groupTitle: ResourceTabGroupTitles.General)
                .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                    JavaAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Configuration,
                    "Configuration",
                    20,
                    groupTitle: ResourceTabGroupTitles.General)
                .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                    GoAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Configuration,
                    "Configuration",
                    20,
                    groupTitle: ResourceTabGroupTitles.General)
                .AddResourceConfigurationView<SharedPages.ApplicationEnvironment>(
                    ExecutableApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Environment,
                    "Environment",
                    25,
                    groupTitle: ResourceTabGroupTitles.Management)
                .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                    ExecutableApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Storage,
                    "Storage",
                    30,
                    groupTitle: ResourceTabGroupTitles.Storage,
                    icon: "storage")
                .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                    AspNetCoreProjectResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Storage,
                    "Storage",
                    30,
                    groupTitle: ResourceTabGroupTitles.Storage,
                    icon: "storage")
                .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                    JavaScriptAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Storage,
                    "Storage",
                    30,
                    groupTitle: ResourceTabGroupTitles.Storage,
                    icon: "storage")
                .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                    JavaAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Storage,
                    "Storage",
                    30,
                    groupTitle: ResourceTabGroupTitles.Storage,
                    icon: "storage")
                .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                    GoAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Storage,
                    "Storage",
                    30,
                    groupTitle: ResourceTabGroupTitles.Storage,
                    icon: "storage")
                .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                    ExecutableApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Endpoints,
                    "application.exposure-actions",
                    "Application exposure",
                    10)
                .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                    AspNetCoreProjectResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Endpoints,
                    "application.exposure-actions",
                    "Application exposure",
                    10)
                .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                    JavaScriptAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Endpoints,
                    "application.exposure-actions",
                    "Application exposure",
                    10)
                .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                    JavaAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Endpoints,
                    "application.exposure-actions",
                    "Application exposure",
                    10)
                .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                    GoAppResourceTypeProvider.ResourceTypeId.ToString(),
                    ResourcePredefinedViewIds.Endpoints,
                    "application.exposure-actions",
                    "Application exposure",
                    10);
        }

        resourceTypes
            .AddResourceType<SharedPages.RegisterProviderResource>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                "Container app",
                "Create a container application on a selected runtime host.",
                "container",
                26,
                probeOptions: new ResourceTypeProbeOptions(SupportsHealth: true),
                resourceClass: ResourceManagerResourceClass.Container)
            .AddResourceType<SharedPages.RegisterProviderResource>(
                SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                "SQL Server",
                "Create SQL Server on a selected runtime host.",
                "database-server",
                27,
                probeOptions: new ResourceTypeProbeOptions(
                    [
                        new ResourceHealthCheck(
                            CreateSqlServerProbeSource(),
                            ResourceProbeType.Liveness,
                            "liveness")
                ]),
                resourceClass: ResourceManagerResourceClass.Service)
            .AddResourceType<SharedPages.RegisterProviderResource>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                "RabbitMQ",
                "Create a RabbitMQ broker on a selected runtime host.",
                "queue",
                28,
                resourceClass: ResourceManagerResourceClass.Service)
            .AddResourceType<ConfigurationPages.RegisterConfigurationService>(
                EventBrokerResourceTypeProvider.ResourceTypeId.ToString(),
                "Event Broker",
                "Create an Event Broker with a service endpoint.",
                "queue",
                29,
                resourceClass: ResourceManagerResourceClass.Service)
            .AddResourceType<SharedPages.RegisterProviderResource>(
                SqlDatabaseResourceTypeProvider.ResourceTypeId.ToString(),
                "SQL Database",
                "Register a database under an existing SQL Server.",
                "database-item",
                30,
                resourceClass: ResourceManagerResourceClass.Service)
            .AddResourceType<ConfigurationPages.RegisterConfigurationService>(
                ConfigurationStoreResourceTypeProvider.ResourceTypeId.ToString(),
                "Configuration Store",
                "Create a Configuration Store with a service endpoint.",
                "settings",
                31,
                resourceClass: ResourceManagerResourceClass.Configuration)
            .AddResourceType<ConfigurationPages.RegisterConfigurationService>(
                SecretsVaultResourceTypeProvider.ResourceTypeId.ToString(),
                "Secrets Vault",
                "Create a Secrets Vault with a service endpoint.",
                "key",
                32,
                resourceClass: ResourceManagerResourceClass.SecretsVault)
            .AddResourceType<ConfigurationPages.RegisterConfigurationService>(
                DeviceRegistryResourceTypeProvider.ResourceTypeId.ToString(),
                "Device Registry",
                "Create a Device Registry with a service endpoint.",
                "devices",
                33,
                resourceClass: ResourceManagerResourceClass.Service)
            .AddResourceType<ConfigurationPages.RegisterConfigurationService>(
                BlobContainerResourceTypeProvider.ProviderId,
                "Blob Container",
                "Register an existing CloudShell Blob Storage container.",
                "storage",
                34,
                resourceClass: ResourceManagerResourceClass.Storage)
            .AddResourceOperationsPane<BlobStorage.BlobObjects>(
                BlobContainerResourceTypeProvider.ProviderId,
                new ResourceViewId(ResourceTabGroupIds.General, "blobs"),
                "Blobs",
                20,
                groupTitle: ResourceTabGroupTitles.General,
                icon: "storage")
            .AddResourceOperationsPane<ConfigurationPages.ConfigurationStoreValues>(
                ConfigurationStoreResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.General, "values"),
                "Values",
                20,
                groupTitle: ResourceTabGroupTitles.General,
                icon: "settings")
            .AddResourceOperationsPane<ConfigurationPages.SecretsVaultSecrets>(
                SecretsVaultResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.General, "secrets"),
                "Secrets",
                20,
                groupTitle: ResourceTabGroupTitles.General,
                icon: "secrets")
            .AddResourceOperationsPane<ConfigurationPages.SecretsVaultCertificates>(
                SecretsVaultResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.General, "certificates"),
                "Certificates",
                30,
                groupTitle: ResourceTabGroupTitles.General,
                icon: "certificates")
            .AddResourceOperationsPane<DeviceRegistryPages.DeviceRegistryDevices>(
                DeviceRegistryResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.General, "enrolled-devices"),
                "Devices",
                20,
                groupTitle: ResourceTabGroupTitles.General,
                icon: "devices")
            .AddResourceConfigurationView<DeviceRegistryPages.DeviceRegistryEnrollmentProfiles>(
                DeviceRegistryResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.General, "enrollment-profiles"),
                "Enrollment profiles",
                30,
                groupTitle: ResourceTabGroupTitles.General,
                icon: "identity")
            .AddResourceOperationsPane<EventBrokerPages.EventBrokerStreams>(
                EventBrokerResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.General, "streams"),
                "Streams",
                20,
                groupTitle: ResourceTabGroupTitles.General,
                icon: "queue")
            .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                IdentityProvisioningResourceTypeProvider.ResourceTypeId.ToString(),
                "Identity Provisioning",
                "Register provisioning for a host-configured identity provider.",
                "identity",
                34,
                resourceClass: ResourceManagerResourceClass.Infrastructure)
            .AddResourceType<SharedPages.RegisterProviderResource>(
                ContainerHostResourceTypeProvider.ResourceTypeId.ToString(),
                "Container Host",
                "Register a container host and its published service address.",
                "container-host",
                35,
                resourceClass: ResourceManagerResourceClass.Infrastructure)
            .AddResourceType<SharedPages.RegisterProviderResource>(
                DockerHostResourceTypeProvider.ResourceTypeId.ToString(),
                "Docker Host",
                "Register a Docker host and its published service address.",
                "container-host",
                35,
                resourceClass: ResourceManagerResourceClass.Infrastructure)
            .AddResourceType<SharedPages.RegisterProviderResource>(
                DockerContainerResourceTypeProvider.ResourceTypeId.ToString(),
                "Docker Container",
                "Create a container on a selected Docker host.",
                "container",
                36,
                resourceClass: ResourceManagerResourceClass.Container)
            .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                HostConfigurationSourceResourceTypeProvider.ResourceTypeId.ToString(),
                "Host Configuration Source",
                "Register a configuration source inspected by the Control Plane host.",
                "settings",
                37,
                resourceClass: ResourceManagerResourceClass.Configuration)
            .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                DevTunnelResourceTypeProvider.ResourceTypeId.ToString(),
                "Development Tunnel",
                "Expose a local endpoint using a temporary or reserved URL and explicit access policy.",
                "network",
                38,
                resourceClass: ResourceManagerResourceClass.Network,
                requiresResourceDefinitionSupport: true)
            .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                VirtualNetworkResourceTypeProvider.ResourceTypeId.ToString(),
                "Virtual Network",
                "Create a logical network with an optional host networking resource.",
                "network",
                38,
                resourceClass: ResourceManagerResourceClass.Network)
            .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                LocalHostNetworkResourceTypeProvider.ResourceTypeId.ToString(),
                "Local Host Networking",
                "Register local host networking for an installed mapping adapter.",
                "network",
                39,
                resourceClass: ResourceManagerResourceClass.Infrastructure)
            .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                MacOSHostNetworkResourceTypeProvider.ResourceTypeId.ToString(),
                "macOS Host Networking",
                "Register networking for a macOS host mapping adapter.",
                "network",
                40,
                resourceClass: ResourceManagerResourceClass.Infrastructure)
            .AddResourceType<SharedPages.RegisterInfrastructureResource>(
                LocalVolumeResourceTypeProvider.ResourceTypeId.ToString(),
                "Local Volume",
                "Register a local volume managed by a host provisioner.",
                "storage",
                41,
                resourceClass: ResourceManagerResourceClass.Storage)
            .AddResourceTypeEndpoint(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                ResourceEndpointDescriptor.Http(defaultAssignment: ResourceEndpointAssignment.Auto))
            .AddResourceTypeEndpoint(
                SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                ResourceEndpointDescriptor.Tcp("tds", 1433, supportsPortRemapping: false))
            .AddResourceTypeEndpoint(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                ResourceEndpointDescriptor.Tcp("amqp", 5672, supportsPortRemapping: false))
            .AddResourceTypeEndpoint(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                ResourceEndpointDescriptor.Http("management", 15672, supportsPortRemapping: false))
            .AddResourceOperationsPane<ContainerAppPages.ApplicationDeployment>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.Application, "deployment"),
                "Deployment",
                20,
                groupTitle: ResourceTabGroupTitles.Application,
                icon: "deployment")
            .AddResourceOperationsPane<ContainerAppPages.ApplicationRevisions>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.Application, "revisions"),
                "Revisions",
                25,
                groupTitle: ResourceTabGroupTitles.Application,
                icon: "runtime")
            .AddResourceOperationsPane<ContainerAppPages.ContainerApplicationScaling>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.Application, "scale-replicas"),
                "Scale and replicas",
                30,
                groupTitle: ResourceTabGroupTitles.Application,
                icon: "scale")
            .AddResourceOperationsPane<ContainerAppPages.ApplicationMonitoring>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Monitoring,
                "Monitoring",
                45,
                groupTitle: ResourceTabGroupTitles.Management,
                icon: "metrics")
            .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Configuration,
                "Configuration",
                50,
                groupTitle: ResourceTabGroupTitles.General)
            .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Endpoints,
                "application.exposure-actions",
                "Application exposure",
                10)
            .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Storage,
                "Storage",
                60,
                groupTitle: ResourceTabGroupTitles.Storage,
                icon: "storage")
            .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Storage,
                "Storage",
                30,
                groupTitle: ResourceTabGroupTitles.Storage,
                icon: "storage")
            .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Configuration,
                "Configuration",
                20,
                groupTitle: ResourceTabGroupTitles.General)
            .AddResourceConfigurationView<SharedPages.ApplicationEnvironment>(
                SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Environment,
                "Environment",
                25,
                groupTitle: ResourceTabGroupTitles.Management)
            .AddResourceConfigurationView<SharedPages.ApplicationConfiguration>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Configuration,
                "Configuration",
                20,
                groupTitle: ResourceTabGroupTitles.General)
            .AddResourceConfigurationView<SharedPages.ApplicationEnvironment>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Environment,
                "Environment",
                25,
                groupTitle: ResourceTabGroupTitles.Management)
            .AddResourceOperationsPane<SharedPages.ApplicationStorage>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Storage,
                "Storage",
                30,
                groupTitle: ResourceTabGroupTitles.Storage,
                icon: "storage")
            .AddResourceOperationsPane<RabbitMQPages.RabbitMQBroker>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.Messaging, "broker"),
                "Broker",
                35,
                groupTitle: ResourceTabGroupTitles.Messaging,
                icon: "queue")
            .AddResourceOperationsPane<RabbitMQPages.RabbitMQDashboard>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.Messaging, "broker-status"),
                "Broker status",
                37,
                groupTitle: ResourceTabGroupTitles.Messaging,
                icon: "metrics")
            .AddResourceOperationsPane<RabbitMQPages.RabbitMQTopology>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.Messaging, "topology"),
                "Topology",
                40,
                groupTitle: ResourceTabGroupTitles.Messaging,
                icon: "queue")
            .AddResourceOperationsPane<SqlServerPages.SqlServerDatabases>(
                SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                new ResourceViewId(ResourceTabGroupIds.Application, "databases"),
                "Databases",
                35,
                groupTitle: "Data",
                icon: "database-item")
            .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                SqlServerResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Endpoints,
                "application.exposure-actions",
                "Application exposure",
                10)
            .AddResourcePredefinedViewSection<SharedPages.ApplicationEndpointActions>(
                RabbitMQResourceTypeProvider.ResourceTypeId.ToString(),
                ResourcePredefinedViewIds.Endpoints,
                "application.exposure-actions",
                "Application exposure",
                10);
    }

    private static ResourceProbeSource CreateSqlServerProbeSource() =>
        new(
            "application.sql-server",
            Metadata: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["endpoint"] = "tds",
                ["database"] = "master"
            });

    private sealed class EmptyResourceDeploymentManager : IResourceDeploymentManager
    {
        public Task<IReadOnlyList<ResourceDeploymentRecord>> ListResourceDeploymentsAsync(
            ResourceDeploymentQuery? query = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ResourceDeploymentRecord>>([]);
    }

    private sealed class EmptyResourceReplicaSlotStateManager : IResourceReplicaSlotStateManager
    {
        public Task<IReadOnlyList<ResourceReplicaSlotState>> ListReplicaSlotStatesAsync(
            ResourceReplicaSlotStateQuery? query = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ResourceReplicaSlotState>>([]);
    }
}

public static class BuiltInProviderResourceManagerUiHostExtensions
{
    public static ICloudShellBuilder AddBuiltInProviderResourceManagerUi(
        this ICloudShellBuilder builder,
        Action<BuiltInProviderResourceManagerUiOptions>? configure,
        CloudShellExtensionActivationPolicy activationPolicy = CloudShellExtensionActivationPolicy.Enabled)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new BuiltInProviderResourceManagerUiOptions();
        configure?.Invoke(options);

        return builder.AddExtension(new BuiltInProviderResourceManagerUiExtension(options), activationPolicy);
    }

    public static ICloudShellBuilder AddBuiltInProviderResourceManagerUi(
        this ICloudShellBuilder builder,
        CloudShellExtensionActivationPolicy activationPolicy = CloudShellExtensionActivationPolicy.Enabled) =>
        AddBuiltInProviderResourceManagerUi(builder, configure: null, activationPolicy);
}

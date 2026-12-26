using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.Logging;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Notifications;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using CloudShell.Abstractions.Usage;
using CloudShell.ControlPlane;
using CloudShell.ControlPlane.DeploymentArtifacts;
using CloudShell.ControlPlane.Api;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Logs;
using CloudShell.ControlPlane.Notifications;
using CloudShell.ControlPlane.Observability;
using CloudShell.ControlPlane.ResourceManager;
using CloudShell.ControlPlane.ResourceManager.Deployment;
using CloudShell.ControlPlane.ResourceManager.Health;
using CloudShell.ControlPlane.ResourceManager.Identity;
using CloudShell.ControlPlane.ResourceManager.Networking;
using CloudShell.ControlPlane.ResourceManager.Orchestration;
using CloudShell.ControlPlane.ResourceManager.Platform;
using CloudShell.ControlPlane.ResourceManager.Recovery;
using CloudShell.ControlPlane.Shell;
using CloudShell.ControlPlane.Usage;
using CloudShell.Persistence;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Hosting;

public static class CloudShellControlPlaneApplicationBuilderExtensions
{
    public static IControlPlaneBuilder AddCloudShellControlPlane(
        this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHttpClient();
        builder.Services.AddHttpClient(ResourceHealthProbeService.HttpClientName);
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning);
        builder.Logging.AddFilter(CloudShellLogCategories.ResourceHealthProbeHttpClient, LogLevel.Warning);
        builder.Services.AddCloudShellControlPlaneOpenApi();
        builder.Services.Configure<ResourceManagerOptions>(
            builder.Configuration.GetSection(ResourceManagerOptions.SectionName));
        builder.Services.Configure<ResourceHealthOptions>(
            builder.Configuration.GetSection(ResourceHealthOptions.SectionName));
        builder.Services.Configure<ResourceRecoveryOptions>(
            builder.Configuration.GetSection(ResourceRecoveryOptions.SectionName));
        builder.Services.Configure<ResourceIdentityOptions>(
            builder.Configuration.GetSection(ResourceIdentityOptions.SectionName));
        builder.Services.Configure<TelemetryOptions>(
            builder.Configuration.GetSection(TelemetryOptions.SectionName));
        builder.Services.Configure<UsageOptions>(
            builder.Configuration.GetSection(UsageOptions.SectionName));
        builder.Services.Configure<UsageRecordingOptions>(
            builder.Configuration.GetSection(UsageRecordingOptions.SectionName));
        builder.Services.Configure<DeploymentArtifactOptions>(
            builder.Configuration.GetSection(DeploymentArtifactOptions.SectionName));
        builder.Services.Configure<FileLogProviderOptions>(
            builder.Configuration.GetSection(FileLogProviderOptions.SectionName));

        var authentication = builder.Services.AddCloudShellAuthentication(builder.Configuration);
        EnvironmentAdmission.Register(builder.Services, builder.Configuration, authentication);
        CloudShellDataDirectory.Configure(builder);
        ConfigurePersistence(builder);
        ManagedBlobStorage.Configure(builder, authentication);

        var controlPlane = builder.Services.AddControlPlane();
        if (authentication.BuiltInAuthority.Enabled && builder.Configuration["CloudShell:BlobStorage:ManagedEndpoint"] is not null)
            controlPlane.AddIdentityProvider(BuiltInResourceIdentityRegistry.ManagedProviderId,
                "Managed Blob Storage", ResourceIdentityProviderKind.BuiltIn);
        builder.Services.AddSingleton(serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<ResourceIdentityOptions>>()
                .Value
                .ToCatalog());
        builder.Services.TryAddSingleton(new InMemoryIdentitySetupOptions());

        builder.Services.AddScoped<IResourceGroupStore, AuthorizedResourceGroupStore>();
        builder.Services.AddScoped<IResourceRegistrationStore, AuthorizedResourceRegistrationStore>();
        builder.Services.TryAddSingleton(ResourceEnvironmentScope.Create(builder.Environment.ContentRootPath,
            builder.Environment.EnvironmentName, builder.Configuration["CloudShell:InstanceId"], builder.Configuration["CloudShell:EnvironmentId"]));
        builder.Services.AddScoped<IResourceTagColorManager, ResourceTagColorManager>();
        builder.Services.AddScoped<IResourceManagerStore, ResourceManagerStore>();
        builder.Services.AddScoped<ILogStore, LogStore>();
        builder.Services.TryAddSingleton<InMemoryResourceEventStore>();
        builder.Services.TryAddSingleton<IResourceEventStore>(
            serviceProvider => serviceProvider.GetRequiredService<InMemoryResourceEventStore>());
        builder.Services.RemoveAll<IResourceEventSink>();
        builder.Services.AddSingleton<IResourceEventSink, ObservingResourceEventSink>();
        builder.Services.TryAddSingleton<ICloudShellNotificationStore, InMemoryCloudShellNotificationStore>();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceEventNotificationRule, DefaultResourceEventNotificationRule>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceEventObserver, ResourceEventNotificationProjector>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<ILogProvider, ResourceEventLogProvider>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<ILogProvider, FileLogProvider>());
        builder.Services.AddSingleton<InMemoryTraceStore>();
        builder.Services.AddSingleton<InMemoryMetricStore>();
        builder.Services.AddSingleton<InMemoryUsageStore>();
        builder.Services.AddSingleton<MonitoringUsageSampleMapper>();
        builder.Services.AddSingleton<ITraceStore>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<TelemetryOptions>>().Value;
            return string.Equals(
                options.Store,
                TelemetryStores.Database,
                StringComparison.OrdinalIgnoreCase)
                ? serviceProvider.GetRequiredService<EfCoreTelemetryTraceStore>()
                : serviceProvider.GetRequiredService<InMemoryTraceStore>();
        });
        builder.Services.AddSingleton<IMetricStore>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<TelemetryOptions>>().Value;
            return string.Equals(
                options.Store,
                TelemetryStores.Database,
                StringComparison.OrdinalIgnoreCase)
                ? serviceProvider.GetRequiredService<EfCoreTelemetryMetricStore>()
                : serviceProvider.GetRequiredService<InMemoryMetricStore>();
        });
        builder.Services.TryAddSingleton<IUsageStore>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<UsageOptions>>().Value;
            return string.Equals(
                options.Store,
                UsageStores.Database,
                StringComparison.OrdinalIgnoreCase)
                ? serviceProvider.GetRequiredService<EfCoreUsageStore>()
                : serviceProvider.GetRequiredService<InMemoryUsageStore>();
        });
        builder.Services.TryAddSingleton<IDeploymentArtifactStore, FileSystemDeploymentArtifactStore>();
        builder.Services.TryAddSingleton<IDeploymentArtifactContentStore>(
            serviceProvider => serviceProvider.GetRequiredService<IDeploymentArtifactStore>());
        builder.Services.TryAddSingleton<ResourceHealthRefreshCoordinator>();
        builder.Services.TryAddSingleton<InMemoryResourceHealthStore>();
        builder.Services.TryAddSingleton<IResourceRecoveryStore, InMemoryResourceRecoveryStore>();
        builder.Services.AddSingleton<IResourceHealthStore>(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<ResourceHealthOptions>>().Value;
            return string.Equals(
                options.SnapshotStore,
                ResourceHealthSnapshotStores.Database,
                StringComparison.OrdinalIgnoreCase)
                ? serviceProvider.GetRequiredService<EfCoreResourceHealthStore>()
                : serviceProvider.GetRequiredService<InMemoryResourceHealthStore>();
        });
        builder.Services.AddScoped<ResourceHealthProbeService>();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IResourceProbeEvaluator, HttpResourceProbeEvaluator>());
        builder.Services.AddInMemoryResourceModelGraph();
        builder.Services.AddResourceModelGraphServices();
        builder.Services.AddScoped<IContainerHostResolver, ContainerHostResolver>();
        builder.Services.AddScoped<ResourceOrchestratorDeploymentCleanupCoordinator>();
        builder.Services.AddScoped<IResourceOrchestratorDeploymentCleanupCoordinator>(
            serviceProvider => serviceProvider.GetRequiredService<ResourceOrchestratorDeploymentCleanupCoordinator>());
        builder.Services.AddScoped<ResourceOrchestrationService>();
        builder.Services.TryAddSingleton<
            IResourceReplicaGroupReconciliationStore,
            InMemoryResourceReplicaGroupReconciliationStore>();
        builder.Services.TryAddSingleton<ResourceReplicaRepairCoordination>();
        builder.Services.AddScoped<ResourceReplicaGroupReconciliationService>();
        builder.Services.AddScoped<ResourceDeploymentService>();
        builder.Services.AddScoped<IResourceOrchestratorDeploymentCoordinator>(
            serviceProvider => serviceProvider.GetRequiredService<ResourceDeploymentService>());
        builder.Services.AddScoped<ResourceDeclarationStartupService>();
        builder.Services.AddOptions<ResourceStartupRecoveryOptions>();
        builder.Services.AddSingleton<ResourceStartupRecovery>();
        builder.Services.AddScoped<ResourceIdentityProvisioningService>();
        builder.Services.AddScoped<ResourceIdentityProviderSetupService>();
        builder.Services.TryAddScoped<IResourceIdentityProviderSetupCoordinator>(provider =>
            provider.GetRequiredService<ResourceIdentityProviderSetupService>());
        builder.Services.TryAddSingleton<BuiltInResourceIdentityRegistry>();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceIdentityProvisioner, BuiltInResourceIdentityProvisioner>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceIdentityProvisioningStatusProvider, BuiltInResourceIdentityProvisioner>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceIdentityDirectoryProvider, BuiltInResourceIdentityProvisioner>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceIdentityCredentialEnvironmentProvider, BuiltInResourceIdentityCredentialEnvironmentProvider>());
        builder.Services.TryAddSingleton(new PlatformResourceOptions());
        builder.Services.TryAddSingleton(HostOperatingSystem.Current);
        builder.Services.TryAddSingleton<IHostLocalNetworkEnvironment, HostLocalNetworkEnvironment>();
        builder.Services.TryAddSingleton<IHostToolResolver, PathHostToolResolver>();
        builder.Services.TryAddSingleton<
            ILocalHostNameResolverCacheRefreshCommandPlanner,
            LocalHostNameResolverCacheRefreshCommandPlanner>();
        builder.Services.TryAddSingleton<
            ILocalHostNameResolverCacheRefreshCommandRunner,
            ProcessLocalHostNameResolverCacheRefreshCommandRunner>();
        builder.Services.TryAddSingleton<ILocalHostNameResolverCacheRefresher, LocalHostNameResolverCacheRefresher>();
        builder.Services.TryAddSingleton<PlatformResourceStore>();
        builder.Services.TryAddSingleton<DnsNamePublishingObservationStore>();
        builder.Services.TryAddSingleton<LocalHostNamePublishingProvider>();
        builder.Services.TryAddSingleton<LocalHostNetworkProvisioner>();
        builder.Services.TryAddSingleton<LocalHostNetworkProvider>();
        builder.Services.TryAddSingleton<PlatformResourceProvider>();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceMonitoringProvider, VolumeFilesystemMonitoringProvider>());
        builder.Services.AddSingleton<INamePublishingProvider>(
            serviceProvider => serviceProvider.GetRequiredService<LocalHostNamePublishingProvider>());
        builder.Services.AddSingleton<IResourceEndpointMappingProvisioner>(
            serviceProvider => serviceProvider.GetRequiredService<LocalHostNetworkProvisioner>());
        builder.Services.AddSingleton<IResourceOrchestrationDescriptorProvider>(
            serviceProvider => serviceProvider.GetRequiredService<PlatformResourceProvider>());
        builder.Services.AddSingleton<IResourceActionAvailabilityProvider>(
            serviceProvider => serviceProvider.GetRequiredService<PlatformResourceProvider>());
        builder.Services.AddSingleton<IResourceProvider>(
            serviceProvider => serviceProvider.GetRequiredService<PlatformResourceProvider>());
        builder.Services.AddSingleton<IResourceProvider>(
            serviceProvider => serviceProvider.GetRequiredService<LocalHostNetworkProvider>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IResourceProvider, ResourceIdentityProvisioningResourceProvider>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<
                IResourceActionAvailabilityProvider,
                ResourceIdentityProvisioningResourceProvider>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceProvider, MacOSHostNetworkProvider>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceProvider, CloudShellResourceProvider>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceProvider, ManagedResourceProvider>());
        builder.Services.TryAddSingleton<IAccessAuditSink, FileAccessAuditSink>();
        builder.Services.TryAddSingleton<AccessAudit>();
        builder.Services.AddScoped<TenantInvitations>();
        builder.Services.AddScoped<CloudShell.Abstractions.Authentication.ITenantInvitations>(sp => sp.GetRequiredService<TenantInvitations>());
        builder.Services.AddScoped<IAdministrationManager, AdministrationManager>();
        builder.Services.AddScoped<ILifecycleEventManager, LifecycleEventManager>();
        builder.Services.TryAddSingleton<OperatorAccessStore>();
        builder.Services.TryAddScoped<OperatorAccess>();
        builder.Services.AddHostedService<RoleMappingAudit>();
        builder.Services.AddScoped<InProcessControlPlane>();
        builder.Services.AddScoped<IControlPlane>(
            serviceProvider => serviceProvider.GetRequiredService<InProcessControlPlane>());
        builder.Services.AddScoped<IResourceManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IResourceTemplateManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IResourceEventManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IResourceDeploymentManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IResourceReplicaSlotStateManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<ICloudShellNotificationManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<ILogManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<ITraceManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IMetricManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IUsageManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IResourceHealthManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IResourceRecoveryManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IResourceMonitoringManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.AddScoped<IDeploymentArtifactManager>(
            serviceProvider => serviceProvider.GetRequiredService<IControlPlane>());
        builder.Services.TryAddSingleton<DefaultContainerHostSettingsStore>();
        builder.Services.TryAddSingleton<IDefaultContainerHostSettingsProvider>(
            services => services.GetRequiredService<DefaultContainerHostSettingsStore>());
        builder.Services.TryAddScoped<IDefaultContainerHostSettingsManager, DefaultContainerHostSettingsManager>();
        builder.Services.AddScoped<ControlPlaneUserSettingsProvider>();
        builder.Services.AddScoped<ICloudShellControlPlaneUserSettingsProvider>(
            serviceProvider => serviceProvider.GetRequiredService<ControlPlaneUserSettingsProvider>());
        builder.Services.AddSingleton<ResourceOrchestratorSelectionStore>();
        builder.Services.AddSingleton<IResourceOrchestrationSettings>(
            serviceProvider => serviceProvider.GetRequiredService<ResourceOrchestratorSelectionStore>());
        builder.Services.TryAddSingleton<
            IResourceOrchestratorDeploymentStore,
            InMemoryResourceOrchestratorDeploymentStore>();
        builder.Services.AddScoped<IResourceOrchestrationCatalog, ResourceOrchestrationCatalog>();
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IResourceOrchestratorDeploymentApplier, DefaultResourceDeploymentService>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IResourceOrchestrator, DefaultResourceOrchestrator>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, HostScopedResourceShutdownService>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, ResourceHealthPollingService>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, ResourceRecoveryPollingService>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, MonitoringUsageRecordingService>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, ResourceReplicaGroupReconciliationPollingService>());

        return controlPlane;
    }

    public static IControlPlaneBuilder AddCloudShellControlPlane(
        this WebApplicationBuilder builder,
        Action<IControlPlaneBuilder> configureControlPlane)
    {
        ArgumentNullException.ThrowIfNull(configureControlPlane);

        var controlPlane = builder.AddCloudShellControlPlane();
        configureControlPlane(controlPlane);
        return controlPlane;
    }

    private static void ConfigurePersistence(WebApplicationBuilder builder)
    {
        var persistenceOptions = builder.Configuration
            .GetSection(CloudShellPersistenceOptions.SectionName)
            .Get<CloudShellPersistenceOptions>()
            ?? new CloudShellPersistenceOptions();
        var identityPersistenceOptions = ResolveBuiltInIdentityPersistenceOptions(
            builder.Configuration,
            persistenceOptions);

        ResolveSqlitePaths(
            persistenceOptions,
            identityPersistenceOptions,
            builder.Configuration,
            builder.Environment);
        ValidateSeparatePersistenceStores(persistenceOptions, identityPersistenceOptions);
        builder.Services.AddCloudShellPersistence(persistenceOptions, identityPersistenceOptions);
    }

    private static BuiltInIdentityPersistenceOptions ResolveBuiltInIdentityPersistenceOptions(
        IConfiguration configuration,
        CloudShellPersistenceOptions persistenceOptions)
    {
        var identitySection = configuration.GetSection(BuiltInIdentityPersistenceOptions.SectionName);
        if (identitySection.Exists())
        {
            return identitySection.Get<BuiltInIdentityPersistenceOptions>() ??
                new BuiltInIdentityPersistenceOptions();
        }

        var legacyIdentityConnectionString =
            configuration.GetSection(CloudShellPersistenceOptions.SectionName)["IdentityConnectionString"];
        if (!string.IsNullOrWhiteSpace(legacyIdentityConnectionString))
        {
            return new BuiltInIdentityPersistenceOptions
            {
                Provider = persistenceOptions.Provider,
                ConnectionString = legacyIdentityConnectionString
            };
        }

        return new BuiltInIdentityPersistenceOptions();
    }

    private static void ResolveSqlitePaths(
        CloudShellPersistenceOptions options,
        BuiltInIdentityPersistenceOptions identityOptions,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var storage = CloudShellDataDirectory.Storage(configuration);
        var dataRootPath = CloudShellDataDirectory.ResolveRoot(configuration, environment);
        if (options.Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            options.ConnectionString = ResolveSqlitePath(
                options.ConnectionString,
                dataRootPath, storage);
        }

        if (identityOptions.Provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            identityOptions.ConnectionString = ResolveSqlitePath(
                identityOptions.ConnectionString,
                dataRootPath, storage);
        }
    }

    private static void ValidateSeparatePersistenceStores(
        CloudShellPersistenceOptions persistenceOptions,
        BuiltInIdentityPersistenceOptions identityPersistenceOptions)
    {
        if (string.Equals(
                persistenceOptions.Provider,
                identityPersistenceOptions.Provider,
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                NormalizeConnectionString(persistenceOptions.ConnectionString),
                NormalizeConnectionString(identityPersistenceOptions.ConnectionString),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Resource Manager persistence and built-in identity persistence must use separate databases. Configure Persistence:ConnectionString and Identity:BuiltIn:Persistence:ConnectionString with distinct stores.");
        }
    }

    private static string NormalizeConnectionString(string connectionString) =>
        connectionString.Trim().TrimEnd(';');

    private static string ResolveSqlitePath(string connectionString, string contentRootPath, ResourceStorage? storage)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource) ||
            builder.DataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase) ||
            storage is null && Path.IsPathRooted(builder.DataSource))
        {
            return connectionString;
        }

        var fullPath = storage?.ControlPlanePath(builder.DataSource) ?? Path.GetFullPath(builder.DataSource, contentRootPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        builder.DataSource = fullPath;
        return builder.ConnectionString;
    }
}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.Configuration;

namespace CloudShell.ControlPlane.Providers;

public static class ContainerApplicationResourceTypeServiceCollectionExtensions
{
    public static IControlPlaneBuilder UseContainerApplicationResourceProvider(
        this IControlPlaneBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddContainerApplicationResourceType();
        builder.Services.AddResourceGraphIntegration();

        return builder;
    }

    public static IServiceCollection AddLocalContainerApplicationResourceTypes(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddDockerHostResourceType();
        services.AddContainerApplicationResourceType();

        return services;
    }

    public static IServiceCollection AddContainerApplicationResourceType(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProviderExecutionDispatcher();
        services.AddNetworkingEndpointGraphShapes();
        services.AddContainerHostResourceType();

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ResourceClassDefinition) &&
                descriptor.ImplementationInstance is ResourceClassDefinition classDefinition &&
                classDefinition.ClassId == ContainerApplicationResourceTypeProvider.ClassId))
        {
            services.AddSingleton(ContainerApplicationResourceTypeProvider.ClassDefinition);
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceTypeProvider, ContainerApplicationResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceChangeApplyProvider, ContainerApplicationResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceDefinitionApplyProvider, ContainerApplicationResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceCapabilityProvider, VolumeConsumerCapabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceCapabilityProjector, VolumeConsumerCapabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceCapabilityAttributeProvider, VolumeConsumerCapabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceCapabilityAttributeProvider, EnvironmentVariablesCapabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceDefinitionGraphValidator, VolumeConsumerGraphValidator>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceDefinitionGraphValidator, ContainerApplicationGraphValidator>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceGraphDependencyProvider, VolumeConsumerGraphDependencyProvider>());
        services.TryAddSingleton<
            IContainerApplicationRuntimeHandler,
            NoopContainerApplicationRuntimeHandler>();
        services.AddContainerHostCommandPlatform();
        services.TryAddSingleton<
            ILocalContainerApplicationCommandRunner,
            ProcessLocalContainerApplicationCommandRunner>();
        services.TryAddSingleton<IContainerHostRuntime, CommandContainerHostRuntime>();
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<ILogProvider, LocalContainerApplicationRuntimeLogProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceModelResourceManagerObservabilityProvider, ContainerApplicationResourceModelObservabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceMonitoringProvider, LocalContainerApplicationRuntimeMonitoringProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationStartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationStopExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationRestartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationImageApplyExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationReplicasApplyExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationOrchestratorServicePrepareExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationRoutingReconcileExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationRoutingTearDownExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationServiceInstanceStartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ContainerApplicationServiceInstanceStopExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, ContainerApplicationStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, ContainerApplicationStopOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, ContainerApplicationRestartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, ContainerApplicationImageUpdateOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, ContainerApplicationReplicasUpdateOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, ContainerApplicationStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, ContainerApplicationStopOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, ContainerApplicationRestartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, ContainerApplicationImageUpdateOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, ContainerApplicationReplicasUpdateOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceProjectionProvider, ContainerApplicationResourceProjectionProvider>());

        return services;
    }

    public static IServiceCollection AddLocalContainerApplicationProcessRuntime(
        this IServiceCollection services,
        Action<LocalContainerApplicationProcessRuntimeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton<IConfiguration>(_ => new ConfigurationManager());
        services.AddOptions<ProcessRuntimeSupervisionOptions>();
        services.TryAddSingleton<LocalContainerApplicationProcessRuntimeBridge>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Hosting.IHostedService,
            ProcessRuntimeHostLifetime<LocalContainerApplicationProcessRuntimeBridge>>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IResourceProvider, LocalContainerApplicationProcessRuntimeResourceProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ILogProvider, LocalContainerApplicationProcessRuntimeLogProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceMonitoringProvider, LocalContainerApplicationProcessRuntimeMonitoringProvider>());
        services.Replace(ServiceDescriptor.Singleton<
            IContainerApplicationRuntimeHandler,
            LocalContainerApplicationProcessRuntimeHandler>());

        return services;
    }

    public static IServiceCollection AddDeferredContainerApplicationRuntime(
        this IServiceCollection services,
        Action<DeferredContainerApplicationRuntimeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.TryAddSingleton<DeferredContainerApplicationRuntimeHandler>();
        services.TryAddSingleton<IDeferredContainerApplicationRuntimeSelector, DeferredContainerApplicationRuntimeSelector>();
        services.Replace(ServiceDescriptor.Singleton<IContainerApplicationRuntimeHandler>(
            serviceProvider => serviceProvider.GetRequiredService<DeferredContainerApplicationRuntimeHandler>()));

        return services;
    }

    public static IServiceCollection AddDelegatingContainerApplicationRuntime(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<DelegatingContainerApplicationRuntimeHandler>();
        services.Replace(ServiceDescriptor.Singleton<IContainerApplicationRuntimeHandler>(
            serviceProvider => serviceProvider.GetRequiredService<DelegatingContainerApplicationRuntimeHandler>()));
        services.Replace(ServiceDescriptor.Singleton<IContainerApplicationOrchestratorRuntimeHandler>(
            serviceProvider => serviceProvider.GetRequiredService<DelegatingContainerApplicationRuntimeHandler>()));

        return services;
    }

    public static IServiceCollection AddLocalDockerContainerApplicationRuntime(
        this IServiceCollection services,
        Action<LocalDockerContainerApplicationRuntimeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (configure is not null)
        {
            services.Configure(configure);
        }

        services.AddFileSystemVolumeMountResolver();
        services.AddHostedService<ContainerScalingRecoveryService>();
        services.TryAddSingleton<ILocalDockerContainerApplicationRuntimeBridge, LocalDockerContainerApplicationRuntimeBridge>();
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IResourceDeploymentRevisionProvider, DockerDeploymentRevisionProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IContainerApplicationRuntimeTarget, LocalDockerContainerApplicationRuntimeTarget>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOrchestrationDescriptorProvider, LocalDockerContainerApplicationOrchestrationDescriptorProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IResourceProvider, LocalDockerContainerApplicationRuntimeResourceProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceReplicaSlotMaterializationProvider, LocalDockerContainerApplicationReplicaSlotMaterializationProvider>());
        services.AddDelegatingContainerApplicationRuntime();

        return services;
    }
}

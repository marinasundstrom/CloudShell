using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

public static class ExecutableApplicationResourceTypeServiceCollectionExtensions
{
    public static IServiceCollection AddExecutableApplicationResourceType(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProviderExecutionDispatcher();

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ResourceClassDefinition) &&
                descriptor.ImplementationInstance is ResourceClassDefinition classDefinition &&
                classDefinition.ClassId == ExecutableApplicationResourceTypeProvider.ClassId))
        {
            services.AddSingleton(ExecutableApplicationResourceTypeProvider.ClassDefinition);
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceTypeProvider, ExecutableApplicationResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceChangeApplyProvider, ExecutableApplicationResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceDefinitionApplyProvider, ExecutableApplicationResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceCapabilityProvider, VolumeConsumerCapabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceCapabilityProjector, VolumeConsumerCapabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceCapabilityAttributeProvider, VolumeConsumerCapabilityProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceDefinitionGraphValidator, VolumeConsumerGraphValidator>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceGraphDependencyProvider, VolumeConsumerGraphDependencyProvider>());
        services.TryAddSingleton<
            IExecutableApplicationRuntimeController,
            ExecutableApplicationProcessRuntimeController>();
        services.TryAddSingleton<IExecutableApplicationRuntimeMonitor>(
            serviceProvider =>
                serviceProvider.GetRequiredService<IExecutableApplicationRuntimeController>()
                    is IExecutableApplicationRuntimeMonitor monitor
                        ? monitor
                        : new NoopExecutableApplicationRuntimeController());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, ExecutableApplicationStartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, ExecutableStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, ExecutableStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceProjectionProvider, ExecutableApplicationResourceProjectionProvider>());

        services.AddOptions<ExecutableProcessRuntimeOptions>();
        services.AddHostedService<ExecutableApplicationHostLifetime>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProviderExecutionHandler, ExecutableStopExecutionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IProviderExecutionHandler, ExecutableRestartExecutionHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProvider, ExecutableStopOperationProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProjector, ExecutableStopOperationProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProvider, ExecutableRestartOperationProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProjector, ExecutableRestartOperationProvider>());

        return services;
    }
}

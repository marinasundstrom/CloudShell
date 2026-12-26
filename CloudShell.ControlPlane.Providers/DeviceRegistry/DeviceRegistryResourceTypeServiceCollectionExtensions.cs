using CloudShell.Abstractions.Hosting;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

public static class DeviceRegistryResourceTypeServiceCollectionExtensions
{
    public static IControlPlaneBuilder UseDeviceRegistryResourceProvider(
        this IControlPlaneBuilder builder,
        Action<DeviceRegistryRuntimeOptions>? configureRuntime = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (configureRuntime is null)
        {
            builder.Services.AddDeviceRegistryResourceType();
        }
        else
        {
            builder.Services.AddDeviceRegistryResourceType(configureRuntime);
        }

        builder.Services.AddResourceGraphIntegration();

        return builder;
    }

    public static IServiceCollection AddDeviceRegistryResourceType(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProviderExecutionDispatcher();
        services.AddBuiltInServiceContainerRuntime();

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ResourceClassDefinition) &&
                descriptor.ImplementationInstance is ResourceClassDefinition classDefinition &&
                classDefinition.ClassId == DeviceRegistryResourceTypeProvider.ClassId))
        {
            services.AddSingleton(DeviceRegistryResourceTypeProvider.ClassDefinition);
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceTypeProvider, DeviceRegistryResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceChangeApplyProvider, DeviceRegistryResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceDefinitionApplyProvider, DeviceRegistryResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, DeviceRegistryStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, DeviceRegistryStopOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, DeviceRegistryRestartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, DeviceRegistryStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, DeviceRegistryStopOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, DeviceRegistryRestartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, DeviceRegistryStartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, DeviceRegistryStopExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, DeviceRegistryRestartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceProjectionProvider, DeviceRegistryResourceProjectionProvider>());
        services.TryAddSingleton(sp => BindStorage(sp, new DeviceRegistryRuntimeOptions()));
        services.TryAddSingleton<IDeviceRegistryRuntimeDeviceManager, DeviceRegistryRuntimeDeviceManager>();
        services.TryAddSingleton<DeviceRegistryProcessRuntimeController>();
        services.AddOptions<ProcessRuntimeSupervisionOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Hosting.IHostedService, ProcessRuntimeHostLifetime<DeviceRegistryProcessRuntimeController>>());
        services.TryAddSingleton<DeviceRegistryContainerRuntimeController>();
        services.TryAddSingleton<IDeviceRegistryRuntimeController>(
            serviceProvider => SelectRuntimeController(serviceProvider));
        services.TryAddSingleton<IDeviceRegistryRuntimeMonitor>(
            serviceProvider => SelectRuntimeMonitor(serviceProvider));

        return services;
    }

    private static DeviceRegistryRuntimeOptions BindStorage(IServiceProvider services, DeviceRegistryRuntimeOptions options)
    {
        if (services.GetService<IResourceStorage>() is { } storage)
            options.DefinitionsDirectory = storage.GetStateDirectory("devices");
        return options;
    }

    public static IServiceCollection AddDeviceRegistryResourceType(
        this IServiceCollection services,
        Action<DeviceRegistryRuntimeOptions> configureRuntime)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureRuntime);

        var options = new DeviceRegistryRuntimeOptions();
        configureRuntime(options);

        services.AddSingleton(sp => BindStorage(sp, options));
        return services.AddDeviceRegistryResourceType();
    }

    private static IDeviceRegistryRuntimeController SelectRuntimeController(
        IServiceProvider serviceProvider) =>
        serviceProvider.GetRequiredService<DeviceRegistryRuntimeOptions>().RuntimeMode switch
        {
            BuiltInServiceRuntimeMode.Process =>
                serviceProvider.GetRequiredService<DeviceRegistryProcessRuntimeController>(),
            BuiltInServiceRuntimeMode.Container =>
                serviceProvider.GetRequiredService<DeviceRegistryContainerRuntimeController>(),
            var mode => throw new InvalidOperationException(
                $"Unsupported built-in service runtime mode '{mode}'.")
        };

    private static IDeviceRegistryRuntimeMonitor SelectRuntimeMonitor(
        IServiceProvider serviceProvider) =>
        (IDeviceRegistryRuntimeMonitor)SelectRuntimeController(serviceProvider);
}

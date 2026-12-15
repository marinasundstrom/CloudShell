using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Providers;

public static class DevTunnelServiceCollectionExtensions
{
    public static IControlPlaneBuilder UseDevTunnels(this IControlPlaneBuilder builder, Action<DevTunnelRuntimeOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(DevTunnelEndpointMappingProvisioner)))
            return builder;
        var options = new DevTunnelRuntimeOptions();
        configure?.Invoke(options);
        builder.Services.AddSingleton(options);
        builder.Services.TryAddSingleton<IEndpointTunnelRuntime, DevTunnelCliRuntime>();
        builder.Services.TryAddSingleton<CloudShellWebUiTunnelTarget>();
        builder.Services.TryAddSingleton<DevTunnelEndpointMappingProvisioner>();
        builder.Services.AddSingleton<IResourceEndpointMappingProvisioner>(services => services.GetRequiredService<DevTunnelEndpointMappingProvisioner>());
        builder.Services.AddSingleton<IResourceEndpointMappingObservationSource>(services => services.GetRequiredService<DevTunnelEndpointMappingProvisioner>());
        builder.Services.AddSingleton<IHostedService>(services => services.GetRequiredService<DevTunnelEndpointMappingProvisioner>());
        builder.Services.AddDevelopmentTunnelResourceType();
        builder.Services.AddResourceModelGraphEndpointMappingReconciler();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProvider, DevTunnelStartOperationProvider>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProjector, DevTunnelStartOperationProvider>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProvider, DevTunnelStopOperationProvider>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceOperationProjector, DevTunnelStopOperationProvider>());
        builder.Services.AddResourceGraphIntegration();
        return builder;
    }
    /// <summary>Registers the shared tunnel-network schema without installing a vendor runtime.</summary>
    public static IServiceCollection AddDevelopmentTunnelResourceType(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceTypeProvider, DevTunnelResourceTypeProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceChangeApplyProvider, DevTunnelResourceTypeProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceDefinitionApplyProvider, DevTunnelResourceTypeProvider>());
        if (!services.Any(descriptor => descriptor.ServiceType == typeof(ResourceClassDefinition) &&
            descriptor.ImplementationInstance is ResourceClassDefinition definition &&
            definition.ClassId == DevTunnelResourceTypeProvider.ClassId))
            services.AddSingleton(DevTunnelResourceTypeProvider.ClassDefinition);
        services.AddVirtualNetworkResourceType();
        return services;
    }

}

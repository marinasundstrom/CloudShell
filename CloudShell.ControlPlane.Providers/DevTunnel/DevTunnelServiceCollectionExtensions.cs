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
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceTypeProvider, DevTunnelResourceTypeProvider>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceChangeApplyProvider, DevTunnelResourceTypeProvider>());
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceDefinitionApplyProvider, DevTunnelResourceTypeProvider>());
        if (!builder.Services.Any(descriptor => descriptor.ServiceType == typeof(ResourceClassDefinition) &&
            descriptor.ImplementationInstance is ResourceClassDefinition definition &&
            definition.ClassId == DevTunnelResourceTypeProvider.ClassId))
            builder.Services.AddSingleton(DevTunnelResourceTypeProvider.ClassDefinition);
        builder.Services.AddVirtualNetworkResourceType();
        builder.Services.AddResourceModelGraphEndpointMappingReconciler();
        builder.Services.AddResourceGraphIntegration();
        return builder;
    }
}

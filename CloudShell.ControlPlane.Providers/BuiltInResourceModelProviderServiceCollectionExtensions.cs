using CloudShell.Abstractions.Hosting;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Providers;

public sealed class BuiltInResourceModelProviderOptions
{
    public string ResourceGraphProviderId { get; set; } =
        ResourceModelResourceProvider.DefaultProviderId;

    public string ResourceGraphProviderDisplayName { get; set; } = "Resource model";

    public bool EnableHostRunApplicationResourceTypes { get; set; } = true;

    public ResourceDefinitionResolutionContext? ResourceDefinitionResolutionContext { get; set; }

    public ResourceModelResourceManagerProjectionOptions? ResourceManagerProjectionOptions { get; set; }
}

public static class BuiltInResourceModelProviderServiceCollectionExtensions
{
    public static IControlPlaneBuilder UseBuiltInResourceModelRuntimeAdapters(
        this IControlPlaneBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddBuiltInResourceModelRuntimeAdapters();

        return builder;
    }

    public static IServiceCollection AddBuiltInResourceModelRuntimeAdapters(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services
            .AddProviderExecutionDispatcher()
            .AddHostIdentityProvisioningRuntime()
            .AddResourceModelGraphEndpointMappingReconciler()
            .AddResourceModelGraphDnsZoneNameMappingReconciler();

        return services;
    }

    public static IControlPlaneBuilder UseBuiltInResourceModelProviders(
        this IControlPlaneBuilder builder,
        Action<BuiltInResourceModelProviderOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = CreateOptions(configure);
        builder.Services.AddBuiltInResourceModelProviderTypes(options);

        builder.UseResourceGraphIntegration(
            options.ResourceGraphProviderId,
            options.ResourceGraphProviderDisplayName,
            options.ResourceDefinitionResolutionContext,
            options.ResourceManagerProjectionOptions);

        return builder;
    }

    public static IServiceCollection AddBuiltInResourceModelProviderTypes(
        this IServiceCollection services,
        Action<BuiltInResourceModelProviderOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddBuiltInResourceModelProviderTypes(CreateOptions(configure));
    }

    private static IServiceCollection AddBuiltInResourceModelProviderTypes(
        this IServiceCollection services,
        BuiltInResourceModelProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddOptions<ProcessRuntimeSupervisionOptions>().PostConfigure<IServiceProvider>((policy, sp) =>
        {
            if (policy.OwnershipDirectory is not null && sp.GetService<IResourceStorage>() is { } storage)
                policy.OwnershipDirectory = storage.GetStateDirectory("process-ownership");
        });
        services.AddOptions<ExecutableProcessRuntimeOptions>().PostConfigure<IServiceProvider>((policy, sp) =>
        {
            if (policy.OwnershipDirectory is not null && sp.GetService<IResourceStorage>() is { } storage)
                policy.OwnershipDirectory = storage.GetStateDirectory("executable-ownership");
        });

        if (options.EnableHostRunApplicationResourceTypes)
        {
            services
                .AddExecutableApplicationResourceType()
                .AddDotnetAppResourceType()
                .AddJavaScriptAppResourceType()
                .AddJavaAppResourceType()
                .AddGoAppResourceType()
                .AddPythonAppResourceType();
        }

        services
            .AddContainerApplicationResourceType()
            .AddDockerHostResourceType()
            .AddDockerContainerResourceType()
            .AddContainerHostResourceType()
            .AddStorageResourceType()
            .AddCloudShellVolumeResourceType()
            .AddSqlServerResourceType()
            .AddSqlDatabaseResourceType()
            .AddRabbitMQResourceType()
            .AddEventBrokerResourceType()
            .AddDeviceRegistryResourceType()
            .AddHostConfigurationSourceResourceType()
            .AddLocalVolumeResourceType()
            .AddIdentityProvisioningResourceType()
            .AddNetworkResourceType()
            .AddVirtualNetworkResourceType()
            .AddLocalHostNetworkResourceType()
            .AddMacOSHostNetworkResourceType()
            .AddDnsZoneResourceType()
            .AddNameMappingResourceType()
            .AddLoadBalancerResourceType()
            .AddServiceResourceType();

        services.AddConfigurationStoreResourceType();
        services.AddSecretsVaultResourceType();

        return services;
    }

    private static BuiltInResourceModelProviderOptions CreateOptions(
        Action<BuiltInResourceModelProviderOptions>? configure)
    {
        var options = new BuiltInResourceModelProviderOptions();
        configure?.Invoke(options);

        return options;
    }
}

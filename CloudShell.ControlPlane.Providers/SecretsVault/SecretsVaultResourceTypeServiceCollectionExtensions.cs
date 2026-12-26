using CloudShell.Abstractions.Hosting;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

public static class SecretsVaultResourceTypeServiceCollectionExtensions
{
    public static IControlPlaneBuilder UseSecretsVaultResourceProvider(
        this IControlPlaneBuilder builder,
        Action<SecretsVaultRuntimeOptions>? configureRuntime = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (configureRuntime is null)
        {
            builder.Services.AddSecretsVaultResourceType();
        }
        else
        {
            builder.Services.AddSecretsVaultResourceType(configureRuntime);
        }

        builder.Services.AddResourceGraphIntegration();

        return builder;
    }

    public static IServiceCollection AddSecretsVaultResourceType(
        this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddProviderExecutionDispatcher();
        services.AddBuiltInServiceContainerRuntime();

        if (!services.Any(descriptor =>
                descriptor.ServiceType == typeof(ResourceClassDefinition) &&
                descriptor.ImplementationInstance is ResourceClassDefinition classDefinition &&
                classDefinition.ClassId == SecretsVaultResourceTypeProvider.ClassId))
        {
            services.AddSingleton(SecretsVaultResourceTypeProvider.ClassDefinition);
        }

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceTypeProvider, SecretsVaultResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceChangeApplyProvider, SecretsVaultResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceDefinitionApplyProvider, SecretsVaultResourceTypeProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, SecretsVaultStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, SecretsVaultStopOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, SecretsVaultRestartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProvider, SecretsVaultInspectOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, SecretsVaultStartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, SecretsVaultStopOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, SecretsVaultRestartOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceOperationProjector, SecretsVaultInspectOperationProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceProjectionProvider, SecretsVaultResourceProjectionProvider>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, SecretsVaultStartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, SecretsVaultStopExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, SecretsVaultRestartExecutionHandler>());
        services.TryAddEnumerable(
            ServiceDescriptor.Scoped<IProviderExecutionHandler, SecretsVaultInspectExecutionHandler>());
        services.TryAddSingleton(sp => BindStorage(sp, new SecretsVaultRuntimeOptions()));
        services.TryAddSingleton<
            ISecretsVaultRuntimeSecretManager,
            SecretsVaultRuntimeSecretManager>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IResourceModelGraphApplyReconciler, SecretsVaultSeedReconciler>());
        services.TryAddSingleton<SecretsVaultProcessRuntimeController>();
        services.AddOptions<ProcessRuntimeSupervisionOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Hosting.IHostedService, ProcessRuntimeHostLifetime<SecretsVaultProcessRuntimeController>>());
        services.TryAddSingleton<SecretsVaultContainerRuntimeController>();
        services.TryAddSingleton<ISecretsVaultRuntimeController>(
            serviceProvider => SelectRuntimeController(serviceProvider));
        services.TryAddSingleton<ISecretsVaultRuntimeMonitor>(
            serviceProvider => SelectRuntimeMonitor(serviceProvider));
        services.TryAddSingleton<ISecretsVaultInspector, SecretsVaultRuntimeInspector>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<ICertificateReferenceCatalog, SecretsVaultCertificateReferenceCatalog>());

        return services;
    }

    private static SecretsVaultRuntimeOptions BindStorage(IServiceProvider services, SecretsVaultRuntimeOptions options)
    {
        if (services.GetService<IResourceStorage>() is { } storage)
            options.DefinitionsDirectory = storage.GetStateDirectory("vaults");
        return options;
    }

    public static IServiceCollection AddSecretsVaultResourceType(
        this IServiceCollection services,
        Action<SecretsVaultRuntimeOptions> configureRuntime)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureRuntime);

        var options = new SecretsVaultRuntimeOptions();
        configureRuntime(options);

        services.AddSingleton(sp => BindStorage(sp, options));
        return services.AddSecretsVaultResourceType();
    }

    private static ISecretsVaultRuntimeController SelectRuntimeController(
        IServiceProvider serviceProvider) =>
        serviceProvider.GetRequiredService<SecretsVaultRuntimeOptions>().RuntimeMode switch
        {
            BuiltInServiceRuntimeMode.Process =>
                serviceProvider.GetRequiredService<SecretsVaultProcessRuntimeController>(),
            BuiltInServiceRuntimeMode.Container =>
                serviceProvider.GetRequiredService<SecretsVaultContainerRuntimeController>(),
            var mode => throw new InvalidOperationException(
                $"Unsupported built-in service runtime mode '{mode}'.")
        };

    private static ISecretsVaultRuntimeMonitor SelectRuntimeMonitor(
        IServiceProvider serviceProvider) =>
        (ISecretsVaultRuntimeMonitor)SelectRuntimeController(serviceProvider);
}

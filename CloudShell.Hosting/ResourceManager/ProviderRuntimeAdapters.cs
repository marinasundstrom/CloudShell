using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.Hosting.ResourceManager;

/// <summary>Routed views must never fall back to a runtime service owned by the UI host.</summary>
public static class ProviderRuntimeAdapters
{
    public static T? GetProviderAdapter<T>(this IServiceProvider services) where T : class
    {
        var binding = services.GetService<ICloudShellEnvironmentBinding>();
        if (binding is null) return services.GetService<T>();
        return binding.DisplayName is null ? null : services.GetKeyedService<T>(typeof(ICloudShellEnvironmentBinding));
    }

    public static IEnumerable<T> GetProviderAdapters<T>(this IServiceProvider services) where T : class
    {
        var binding = services.GetService<ICloudShellEnvironmentBinding>();
        if (binding is null) return services.GetServices<T>();
        return binding.DisplayName is null ? [] : services.GetKeyedServices<T>(typeof(ICloudShellEnvironmentBinding));
    }

    public static Task<ResourceOrchestrationCatalogSnapshot> GetOrchestrationSnapshotAsync(
        this IServiceProvider services, CancellationToken cancellationToken = default) =>
        services.GetProviderAdapter<IResourceOrchestrationCatalog>()?.GetSnapshotAsync(cancellationToken)
        ?? Task.FromResult(ResourceOrchestrationCatalogSnapshot.Empty);

    internal static IResourceOrchestrationSettings GetOrchestrationSettings(this IServiceProvider services) =>
        services.GetProviderAdapter<IResourceOrchestrationSettings>() ?? new LocalResourceOrchestrationSettings();
}

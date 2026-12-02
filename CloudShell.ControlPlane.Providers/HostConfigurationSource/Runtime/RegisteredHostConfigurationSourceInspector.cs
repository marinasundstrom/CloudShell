using System.Globalization;
using System.Collections.Concurrent;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

/// <summary>A host-approved configuration source. Only an entry count is exposed by inspection.</summary>
public sealed record HostConfigurationInspectionSource(string Name, IConfiguration Configuration);

public sealed class RegisteredHostConfigurationSourceInspector(
    IEnumerable<HostConfigurationInspectionSource> sources) : IHostConfigurationSourceInspector, IResourceModelResourceManagerAttributeProvider
{
    private readonly IReadOnlyDictionary<string, IConfiguration> sources = sources.ToDictionary(
        source => source.Name, source => source.Configuration, StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, int> entryCounts = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string>? GetAttributes(Resource resource)
    {
        var name = resource.Attributes.GetString(HostConfigurationSourceResourceTypeProvider.Attributes.Source);
        return resource.Type.TypeId == HostConfigurationSourceResourceTypeProvider.ResourceTypeId &&
            name is not null && entryCounts.TryGetValue(name, out var count)
                ? new Dictionary<string, string>
                {
                    ["configuration.entries.count"] = count.ToString(CultureInfo.InvariantCulture)
                }
                : null;
    }

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> InspectAsync(
        Resource resource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resource);
        cancellationToken.ThrowIfCancellationRequested();
        var name = resource.Attributes.GetString(HostConfigurationSourceResourceTypeProvider.Attributes.Source);
        if (string.IsNullOrWhiteSpace(name) || !sources.TryGetValue(name, out var configuration))
        {
            return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
            [
                ResourceDefinitionDiagnostic.Error("configuration.host.sourceNotRegistered",
                    "This configuration source has not been registered for inspection on the Control Plane host.",
                    resource.EffectiveResourceId)
            ]);
        }

        try
        {
            var count = 0;
            foreach (var entry in configuration.AsEnumerable())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (entry.Value is not null)
                {
                    count++;
                }
            }

            entryCounts[name] = count;
            return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
            [
                new(ResourceDefinitionDiagnosticSeverity.Information, "configuration.host.inspected",
                    $"Host configuration source contains {count.ToString(CultureInfo.InvariantCulture)} configured entries. Keys and values are not exposed.",
                    resource.EffectiveResourceId)
            ]);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            entryCounts.TryRemove(name, out _);
            // Configuration providers can include paths, keys or values in exceptions.
            return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>(
            [
                ResourceDefinitionDiagnostic.Error("configuration.host.inspectionFailed",
                    "The host configuration source could not be inspected. Check the configuration provider on the Control Plane host.",
                    resource.EffectiveResourceId)
            ]);
        }
    }
}

public static class HostConfigurationInspectionServiceCollectionExtensions
{
    /// <summary>Allows count-only inspection of a named configuration or section on this host.</summary>
    public static IServiceCollection AddHostConfigurationInspectionSource(
        this IServiceCollection services, string name, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configuration);
        if (services.Any(descriptor => descriptor.ImplementationInstance is HostConfigurationInspectionSource source &&
            string.Equals(source.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("A configuration inspection source with this name is already registered.", nameof(name));
        }

        services.AddHostConfigurationSourceResourceType();
        services.AddSingleton(new HostConfigurationInspectionSource(name, configuration));
        services.TryAddSingleton<RegisteredHostConfigurationSourceInspector>();
        services.Replace(ServiceDescriptor.Singleton<IHostConfigurationSourceInspector>(provider =>
            provider.GetRequiredService<RegisteredHostConfigurationSourceInspector>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IResourceModelResourceManagerAttributeProvider,
            HostConfigurationInspectionAttributeProvider>());
        return services;
    }
}

internal sealed class HostConfigurationInspectionAttributeProvider(RegisteredHostConfigurationSourceInspector inspector)
    : IResourceModelResourceManagerAttributeProvider
{
    public IReadOnlyDictionary<string, string>? GetAttributes(Resource resource) => inspector.GetAttributes(resource);
}

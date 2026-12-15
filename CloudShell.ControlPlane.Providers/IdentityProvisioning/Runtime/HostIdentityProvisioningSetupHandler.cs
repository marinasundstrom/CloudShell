using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudShell.ControlPlane.Providers;

/// <summary>Bridges graph setup operations to the host's provider-neutral identity setup pipeline.</summary>
public sealed class HostIdentityProvisioningSetupHandler(IServiceScopeFactory scopeFactory, IServiceProviderIsService serviceCatalog)
    : IIdentityProvisioningSetupHandler
{
    public bool HasCoordinator => serviceCatalog.IsService(typeof(IResourceIdentityProviderSetupCoordinator));

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> SetupAsync(
        Resource resource, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resource);
        cancellationToken.ThrowIfCancellationRequested();
        await using var scope = scopeFactory.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetService<IResourceIdentityProviderSetupCoordinator>();
        if (coordinator is null)
        {
            return [ResourceDefinitionDiagnostic.Error("identity.provisioning.coordinatorMissing",
                "Identity setup requires a Control Plane host identity setup coordinator.", resource.EffectiveResourceId)];
        }

        var result = await coordinator.SetupForResourceAsync(resource.EffectiveResourceId,
            resource.Attributes.GetString(IdentityProvisioningResourceTypeProvider.Attributes.IdentityProviderId),
            cancellationToken);
        return result.SetupDiagnostics.Select(diagnostic => new ResourceDefinitionDiagnostic(
            diagnostic.Severity switch
            {
                ResourceIdentityProvisioningDiagnosticSeverity.Information => ResourceDefinitionDiagnosticSeverity.Information,
                ResourceIdentityProvisioningDiagnosticSeverity.Warning => ResourceDefinitionDiagnosticSeverity.Warning,
                _ => ResourceDefinitionDiagnosticSeverity.Error
            },
            "identity.provisioning.setup" + diagnostic.Severity,
            diagnostic.Message,
            resource.EffectiveResourceId)).ToArray();
    }
}

public static class HostIdentityProvisioningServiceCollectionExtensions
{
    public static IServiceCollection AddHostIdentityProvisioningRuntime(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        // Preserve host overrides regardless of whether they precede built-in registration.
        foreach (var descriptor in services.Where(descriptor =>
            descriptor.ServiceType == typeof(IIdentityProvisioningSetupHandler) &&
            descriptor.ImplementationType == typeof(NoopIdentityProvisioningSetupHandler)).ToArray())
        {
            services.Remove(descriptor);
        }
        services.TryAddSingleton<IIdentityProvisioningSetupHandler, HostIdentityProvisioningSetupHandler>();
        return services;
    }
}

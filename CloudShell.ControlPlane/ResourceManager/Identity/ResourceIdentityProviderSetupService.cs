using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.ResourceManager.Identity;

public sealed class ResourceIdentityProviderSetupService(
    ResourceDeclarationStore declarations,
    ResourceIdentityProviderCatalog identityProviders,
    IEnumerable<IResourceIdentityProviderSetupHandler> setupHandlers) : IResourceIdentityProviderSetupCoordinator
{
    private readonly IReadOnlyList<IResourceIdentityProviderSetupHandler> setupHandlers =
        setupHandlers.ToArray();

    public ResourceIdentityProviderDefinition ResolveProvider(string providerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);

        var effectiveProviders = declarations.CreateIdentityProviderCatalog(identityProviders);
        return effectiveProviders.GetProvider(providerId)
            ?? throw new ControlPlaneException(ControlPlaneError.InvalidRequest(
                $"Resource identity provider '{providerId}' is not registered."));
    }

    public ResourceIdentityProviderDefinition? ResolveProviderForProvisioningResource(string resourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);

        var effectiveProviders = declarations.CreateIdentityProviderCatalog(identityProviders);
        return effectiveProviders.Providers.FirstOrDefault(provider =>
            string.Equals(provider.ProvisioningResourceId, resourceId, StringComparison.OrdinalIgnoreCase));
    }

    public Task<ResourceIdentityProviderSetupResult> SetupForResourceAsync(
        string resourceId,
        string? providerId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        cancellationToken.ThrowIfCancellationRequested();
        var attached = declarations.CreateIdentityProviderCatalog(identityProviders).Providers
            .Where(provider => string.Equals(provider.ProvisioningResourceId, resourceId, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(providerId) || string.Equals(provider.Id, providerId, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (attached.Length != 1)
        {
            return Task.FromResult(new ResourceIdentityProviderSetupResult(providerId ?? resourceId,
                [new(ResourceIdentityProvisioningDiagnosticSeverity.Error,
                    "No matching identity provider is attached to this provisioning resource on the Control Plane host.")]));
        }

        return SetupAsync(attached[0].Id, cancellationToken);
    }

    public async Task<ResourceIdentityProviderSetupResult> SetupAsync(
        string providerId,
        CancellationToken cancellationToken = default)
    {
        var provider = ResolveProvider(providerId);
        var setupHandler = setupHandlers.FirstOrDefault(handler => handler.CanSetup(provider));
        if (setupHandler is null)
        {
            return new ResourceIdentityProviderSetupResult(
                provider.Id,
                [
                    new ResourceIdentityProvisioningDiagnostic(
                        ResourceIdentityProvisioningDiagnosticSeverity.Error,
                        $"No resource identity provider setup handler is registered for provider '{provider.Id}'.",
                        ProviderId: provider.Id)
                ]);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await setupHandler.SetupAsync(
                new ResourceIdentityProviderSetupRequest(provider),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new ResourceIdentityProviderSetupResult(provider.Id,
                [new(ResourceIdentityProvisioningDiagnosticSeverity.Error,
                    "Identity provider setup failed. Check the provider configuration and connectivity on the Control Plane host.",
                    ProviderId: provider.Id)]);
        }
    }
}

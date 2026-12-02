namespace CloudShell.Abstractions.ResourceManager;

/// <summary>
/// Public preview host contract for setting up the identity provider explicitly
/// attached to a provisioning resource. Callers must authorize the resource's
/// identity-provisioning operation before invoking this runtime contract.
/// </summary>
public interface IResourceIdentityProviderSetupCoordinator
{
    Task<ResourceIdentityProviderSetupResult> SetupForResourceAsync(
        string resourceId,
        string? providerId = null,
        CancellationToken cancellationToken = default);
}

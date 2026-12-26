using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Cli;

internal static class ResourceOperationsClient
{
    public static async Task<IReadOnlyList<Resource>> ListAsync(
        ControlPlaneTarget controlPlaneUrl,
        string? bearerToken,
        string? resourceType,
        ResourceClass? resourceClass,
        bool? isRegistered,
        CancellationToken cancellationToken)
    {
        using var client = await ControlPlaneClientFactory.CreateAsync(
            controlPlaneUrl,
            bearerToken,
            cancellationToken);
        return await client.ControlPlane.ListResourcesAsync(
            new ResourceQuery(
                ResourceType: resourceType,
                IsRegistered: isRegistered,
                ResourceClass: resourceClass),
            cancellationToken);
    }

    public static async Task<(Resource? Resource, ResourceDeploymentRevision? Revision)> GetAsync(
        ControlPlaneTarget controlPlaneUrl,
        string? bearerToken,
        string resourceId,
        CancellationToken cancellationToken)
    {
        using var client = await ControlPlaneClientFactory.CreateAsync(
            controlPlaneUrl,
            bearerToken,
            cancellationToken);
        var resource = await client.ControlPlane.GetResourceAsync(resourceId, cancellationToken);
        return (resource, resource is null ? null : await client.ControlPlane.GetDeploymentRevisionAsync(resourceId, cancellationToken));
    }

    public static async Task<ResourceProcedureResult> ExecuteActionAsync(
        ControlPlaneTarget controlPlaneUrl,
        string? bearerToken,
        ResourceActionExecuteCommand command,
        CancellationToken cancellationToken)
    {
        using var client = await ControlPlaneClientFactory.CreateAsync(
            controlPlaneUrl,
            bearerToken,
            cancellationToken);
        return await client.ControlPlane.ExecuteResourceActionAsync(
            new ExecuteResourceActionCommand(
                command.ResourceId,
                command.ActionId,
                command.StartDependencies,
                command.IgnoreDependentWarning,
                TriggeredBy: "CloudShell CLI"),
            cancellationToken);
    }
}

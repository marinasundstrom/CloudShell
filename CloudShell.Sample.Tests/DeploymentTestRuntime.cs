using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceModel;

namespace CloudShell.Sample.Tests;

// Exercise the real deployment coordinator up to the container runtime boundary.
internal sealed class DeploymentTestRuntime : IContainerApplicationRuntimeHandler
{
    internal List<(string Id, string? Image)> Images { get; } = [];

    public ContainerApplicationRuntimeStatus GetStatus(Resource resource) =>
        Images.Any(entry => entry.Id == resource.EffectiveResourceId)
            ? ContainerApplicationRuntimeStatus.Running
            : ContainerApplicationRuntimeStatus.Stopped;

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteLifecycleAsync(
        Resource resource, ResourceOperationId operationId, CancellationToken cancellationToken = default) =>
        ApplyImageAsync(resource, cancellationToken);

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyImageAsync(
        Resource resource, CancellationToken cancellationToken = default)
    {
        Images.Add((resource.EffectiveResourceId,
            resource.Attributes.GetString(ContainerApplicationResourceTypeProvider.Attributes.ContainerImage)));
        return ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]);
    }

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyReplicasAsync(
        Resource resource, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IReadOnlyList<ResourceDefinitionDiagnostic>>([]);
}

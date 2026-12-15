using CloudShell.ControlPlane.ResourceModel;
using ResourceManagerState = CloudShell.Abstractions.ResourceManager.ResourceState;

namespace CloudShell.ControlPlane.Providers;

public sealed class ContainerApplicationResourceManagerStateProvider(
    IContainerApplicationRuntimeHandler? runtimeHandler = null) :
    IResourceModelResourceManagerStateProvider
{
    private readonly IContainerApplicationRuntimeHandler _runtimeHandler =
        runtimeHandler ?? new NoopContainerApplicationRuntimeHandler();

    public ResourceManagerState? GetState(Resource resource)
    {
        if (resource.Type.TypeId != ContainerApplicationResourceTypeProvider.ResourceTypeId)
        {
            return null;
        }

        return _runtimeHandler.GetStatus(resource) switch
        {
            ContainerApplicationRuntimeStatus.Running => ResourceManagerState.Running,
            ContainerApplicationRuntimeStatus.Stopped => ResourceManagerState.Stopped,
            ContainerApplicationRuntimeStatus.Starting => ResourceManagerState.Starting,
            ContainerApplicationRuntimeStatus.Stopping => ResourceManagerState.Stopping,
            ContainerApplicationRuntimeStatus.Failed => ResourceManagerState.Degraded,
            _ => ResourceManagerState.Unknown
        };
    }
}

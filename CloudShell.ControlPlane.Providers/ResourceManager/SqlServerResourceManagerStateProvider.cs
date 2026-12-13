using CloudShell.ControlPlane.ResourceModel;
using ResourceManagerState = CloudShell.Abstractions.ResourceManager.ResourceState;

namespace CloudShell.ControlPlane.Providers;

public sealed class SqlServerResourceManagerStateProvider(
    ISqlServerRuntimeHandler? runtimeHandler = null) :
    IResourceModelResourceManagerStateProvider
{
    private readonly ISqlServerRuntimeHandler _runtimeHandler =
        runtimeHandler ?? new NoopSqlServerRuntimeHandler();

    public ResourceManagerState? GetState(Resource resource)
    {
        if (resource.Type.TypeId != SqlServerResourceTypeProvider.ResourceTypeId)
        {
            return null;
        }

        return _runtimeHandler.GetStatus(resource) switch
        {
            SqlServerRuntimeStatus.Starting => ResourceManagerState.Starting,
            SqlServerRuntimeStatus.Stopping => ResourceManagerState.Stopping,
            SqlServerRuntimeStatus.Running => ResourceManagerState.Running,
            SqlServerRuntimeStatus.Stopped => ResourceManagerState.Stopped,
            _ => ResourceManagerState.Unknown
        };
    }
}

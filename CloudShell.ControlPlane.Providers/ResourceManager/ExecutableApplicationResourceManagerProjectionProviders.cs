using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using ResourceManagerResource = CloudShell.Abstractions.ResourceManager.Resource;

namespace CloudShell.ControlPlane.Providers;

public sealed class ExecutableApplicationResourceManagerMonitoringProvider(
    IExecutableApplicationRuntimeMonitor? runtimeMonitor = null) : IResourceMonitoringProvider
{
    private const string ProviderDisplayName = "Executable application";
    private readonly IExecutableApplicationRuntimeMonitor _runtimeMonitor =
        runtimeMonitor ?? new NoopExecutableApplicationRuntimeController();

    public bool CanMonitor(ResourceManagerResource resource) =>
        string.Equals(
            resource.EffectiveTypeId,
            ExecutableApplicationResourceTypeProvider.ResourceTypeId.ToString(),
            StringComparison.OrdinalIgnoreCase);

    public async Task<ResourceMonitoringSnapshot?> GetMonitoringSnapshotAsync(
        ResourceManagerResource resource,
        CancellationToken cancellationToken = default)
    {
        if (!CanMonitor(resource))
        {
            return null;
        }

        var timestamp = DateTimeOffset.UtcNow;
        var snapshot = await _runtimeMonitor.GetMonitoringSnapshotAsync(
            resource.Id,
            cancellationToken);
        if (snapshot is null)
        {
            var lifecycle = (_runtimeMonitor as IExecutableApplicationLifecycleController)?.GetSnapshot(resource.Id);
            return new ResourceMonitoringSnapshot(
                resource.Id,
                ProviderDisplayName,
                timestamp,
                [],
                lifecycle?.Status.ToString() ?? "Unavailable",
                lifecycle is null ? "The executable application process could not be observed." :
                    $"Process state: {lifecycle.Status}. Last exit code: {lifecycle.LastExitCode?.ToString() ?? "none"}. Automatic restarts: {lifecycle.RestartCount}.");
        }

        return new ResourceMonitoringSnapshot(
            resource.Id,
            ProviderDisplayName,
            snapshot.Timestamp,
            ResourceProcessMonitoringMetricSamples.Create(
                snapshot,
                "Executable application process"),
            "Available",
            "Executable application process metrics.");
    }
}

public sealed class ExecutableApplicationResourceManagerStateProvider(IExecutableApplicationRuntimeController? controller = null)
    : CloudShell.ControlPlane.ResourceModel.IResourceModelResourceManagerStateProvider
{
    public CloudShell.Abstractions.ResourceManager.ResourceState? GetState(Resource resource)
    {
        if (resource.Type.TypeId != ExecutableApplicationResourceTypeProvider.ResourceTypeId) return null;
        if (controller is not IExecutableApplicationLifecycleController lifecycle) return CloudShell.Abstractions.ResourceManager.ResourceState.Unknown;
        return lifecycle.GetSnapshot(resource.EffectiveResourceId).Status switch
        {
            ExecutableProcessStatus.Running => CloudShell.Abstractions.ResourceManager.ResourceState.Running,
            ExecutableProcessStatus.Starting => CloudShell.Abstractions.ResourceManager.ResourceState.Starting,
            ExecutableProcessStatus.Stopping => CloudShell.Abstractions.ResourceManager.ResourceState.Stopping,
            ExecutableProcessStatus.Failed => CloudShell.Abstractions.ResourceManager.ResourceState.Degraded,
            _ => CloudShell.Abstractions.ResourceManager.ResourceState.Stopped
        };
    }
}

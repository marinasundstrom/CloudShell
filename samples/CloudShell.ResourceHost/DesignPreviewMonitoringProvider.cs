using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ResourceHost;

/// <summary>Deterministic telemetry for the opt-in container layout preview.</summary>
public sealed class DesignPreviewMonitoringProvider : IResourceMonitoringProvider
{
    public bool CanMonitor(Resource resource) => resource.Id is
        "sample:container-replica-1" or "sample:container-replica-2" or "sample:container-replica-3";

    public Task<ResourceMonitoringSnapshot?> GetMonitoringSnapshotAsync(Resource resource, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanMonitor(resource)) return Task.FromResult<ResourceMonitoringSnapshot?>(null);
        var now = DateTimeOffset.UtcNow;
        if (resource.Id == "sample:container-replica-3")
            return Task.FromResult<ResourceMonitoringSnapshot?>(new(resource.Id, "Design preview", now, [], "Unavailable",
                "The shared development host has not reported a monitoring sample for this replica yet."));
        var factor = resource.Id == "sample:container-replica-1" ? 1 : 2;
        return Task.FromResult<ResourceMonitoringSnapshot?>(new(resource.Id, "Design preview", now,
        [
            new("resource.cpu.usage", 12.5 * factor, "%", now),
            new("resource.memory.usage", 256 * 1024 * 1024d * factor, "bytes", now),
            new("resource.network.rxBytes", 1536 * 1024 * 1024d * factor, "bytes", now),
            new("resource.network.txBytes", 768 * 1024 * 1024d * factor, "bytes", now),
            new("resource.process.count", 4 * factor, "count", now)
        ], "Available"));
    }
}

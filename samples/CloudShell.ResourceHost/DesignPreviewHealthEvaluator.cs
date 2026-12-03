using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ResourceHost;

/// <summary>Mixed health results for opt-in UI review. Never performs network probes.</summary>
public sealed class DesignPreviewHealthEvaluator : IResourceProbeEvaluator
{
    public static IReadOnlyList<ResourceHealthCheck> Checks { get; } =
    [
        new("/health/live", ResourceProbeType.Liveness, "default", "Process liveness", TimeSpan.FromSeconds(3)),
        new("/health/ready", ResourceProbeType.Readiness, "default", "Readiness", TimeSpan.FromSeconds(5))
    ];

    public bool CanEvaluate(Resource resource, ResourceHealthCheck check) =>
        resource.Id is "sample:api" or "sample:worker" or "sample:database";

    public Task<ResourceHealthCheckResult> EvaluateAsync(Resource resource, ResourceHealthCheck check, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var status = resource.Id switch
        {
            "sample:api" when check.Type == ResourceProbeType.Readiness => ResourceHealthStatus.Unhealthy,
            "sample:worker" => ResourceHealthStatus.Unknown,
            _ => ResourceHealthStatus.Healthy
        };
        var detail = status switch
        {
            ResourceHealthStatus.Unhealthy => "The orders dependency is unavailable. Requests cannot be accepted until the dependency recovers.",
            ResourceHealthStatus.Unknown => "No runtime observation has been reported for this worker.",
            _ => "Probe completed successfully."
        };
        return Task.FromResult(new ResourceHealthCheckResult(check, status, detail,
            new Uri("https://preview.example.test" + check.Path),
            status == ResourceHealthStatus.Unknown ? ResourceHealthCheckOutcome.NoResponse : ResourceHealthCheckOutcome.Responded,
            DateTimeOffset.UtcNow));
    }
}

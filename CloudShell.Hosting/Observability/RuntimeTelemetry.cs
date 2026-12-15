using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Hosting.Observability;

internal static class RuntimeTelemetry
{
    // Local replicas report under their own resource IDs with the owner as telemetry scope.
    // Scope metadata alone cannot establish ownership.
    private static HashSet<string> Producers(IEnumerable<Resource> resources, string? ownerId) =>
        resources.Where(resource => ownerId is not null && resource.IsRuntimeManaged &&
                string.Equals(resource.OwnerResourceId, ownerId, StringComparison.OrdinalIgnoreCase))
            .Select(resource => resource.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static async Task<IReadOnlyList<TraceSpan>> ReadSpansAsync(
        ITraceManager manager, TraceQuery query, IEnumerable<Resource> resources, CancellationToken token)
    {
        var spans = await manager.ListTraceSpansAsync(query, token);
        if (query.ResourceId is null || query.TraceId is not null || query.Scope is not null)
            return spans;
        if (spans.Count != 0)
            return spans.Where(span => string.Equals(span.ResourceId, query.ResourceId, StringComparison.OrdinalIgnoreCase)).ToArray();

        token.ThrowIfCancellationRequested();
        var producers = Producers(resources, query.ResourceId);
        if (producers.Count == 0) return spans;

        var scope = new TelemetryScope(query.ResourceId);
        var scoped = await manager.ListTraceSpansAsync(query with { ResourceId = null, Scope = scope }, token);
        return scoped.Where(span => producers.Contains(span.ResourceId) && scope.Matches(span.SpanAttributes)).ToArray();
    }

    public static async Task<IReadOnlyList<MetricPoint>> ReadPointsAsync(
        IMetricManager manager, MetricQuery query, IEnumerable<Resource> resources, CancellationToken token)
    {
        var points = await manager.ListMetricPointsAsync(query, token);
        if (points.Count != 0 || query.ResourceId is null || query.Scope is not null)
            return points;

        token.ThrowIfCancellationRequested();
        var producers = Producers(resources, query.ResourceId);
        if (producers.Count == 0) return points;

        var scope = new TelemetryScope(query.ResourceId);
        var scoped = await manager.ListMetricPointsAsync(query with { ResourceId = null, Scope = scope }, token);
        return scoped.Where(point => producers.Contains(point.ResourceId) && scope.Matches(point.MetricAttributes)).ToArray();
    }
}

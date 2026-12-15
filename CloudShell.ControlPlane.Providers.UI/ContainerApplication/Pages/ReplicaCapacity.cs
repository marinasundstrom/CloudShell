using System.Globalization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;

internal sealed record ReplicaCapacity(
    IReadOnlyList<Resource> Replicas,
    IReadOnlyDictionary<int, ResourceReplicaSlotState> States,
    IReadOnlyList<ResourceReplicaSlotState> Problems)
{
    public static async Task<ReplicaCapacity> LoadAsync(string id, IResourceManager resources,
        IResourceReplicaSlotStateManager slots, CancellationToken token)
    {
        var children = await resources.ListResourceChildrenAsync(id, token);
        token.ThrowIfCancellationRequested();
        var replicas = children.Where(IsReplicaResource).OrderBy(GetReplicaOrdinal)
            .ThenBy(ResourceDisplayLabels.GetQualifiedLabel, StringComparer.OrdinalIgnoreCase).ToArray();
        var states = await slots.ListReplicaSlotStatesAsync(
            new ResourceReplicaSlotStateQuery(ResourceId: id, MaxRecords: 1000), token);
        token.ThrowIfCancellationRequested();
        var latest = LatestStates(states);
        return new(replicas, latest, PrioritizeProblems(latest.Values));
    }

    public static bool UsesReplicas(Resource? resource, int requested, IReadOnlyList<Resource> replicas) =>
        requested > 1 || replicas.Count > 0 ||
        string.Equals(resource?.ResourceAttributes.GetValueOrDefault(ResourceAttributeNames.ContainerReplicasEnabled),
            "true", StringComparison.OrdinalIgnoreCase);

    public static string FormatRunning(Resource? resource, bool replicated, IReadOnlyList<Resource> replicas)
    {
        if (replicated)
        {
            return replicas.Any(replica => replica.State is not null)
                ? replicas.Count(replica => replica.State == ResourceState.Running).ToString(CultureInfo.InvariantCulture)
                : "Not reported";
        }

        return resource?.State switch
        {
            ResourceState.Running => "1",
            ResourceState.Stopped => "0",
            _ => "Not reported"
        };
    }

    public static Dictionary<int, ResourceReplicaSlotState> LatestStates(IEnumerable<ResourceReplicaSlotState> states) =>
        states.GroupBy(state => state.SlotOrdinal)
            .ToDictionary(group => group.Key, group => group
                .OrderByDescending(state => state.ObservedAt)
                .ThenByDescending(state => state.LastCompletedAt ?? state.LastAttemptedAt)
                .First());

    public static ResourceReplicaSlotState[] PrioritizeProblems(IEnumerable<ResourceReplicaSlotState> states) =>
        states.Where(NeedsAttention)
            .OrderByDescending(state => state.Status == ResourceReplicaSlotReconciliationStatus.RepairFailed)
            .ThenBy(state => state.SlotOrdinal).ToArray();

    public static bool IsAffected(Resource? replica, ResourceReplicaSlotState? state) =>
        replica?.State != ResourceState.Running || (state is not null && NeedsAttention(state));

    public static bool NeedsAttention(ResourceReplicaSlotState state) =>
        state.Status is ResourceReplicaSlotReconciliationStatus.Unhealthy
            or ResourceReplicaSlotReconciliationStatus.Repairing
            or ResourceReplicaSlotReconciliationStatus.RepairFailed;

    public static bool IsReplicaResource(Resource resource) =>
        string.Equals(resource.EffectiveTypeId, "runtime.container", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(
            resource.ResourceAttributes.GetValueOrDefault(ResourceAttributeNames.RuntimeKind),
            "containerReplica",
            StringComparison.OrdinalIgnoreCase);

    public static int GetReplicaOrdinal(Resource resource) =>
        int.TryParse(
            resource.ResourceAttributes.GetValueOrDefault(ResourceAttributeNames.RuntimeReplicaOrdinal),
            out var ordinal)
            ? ordinal
            : int.MaxValue;

    public static string GetReplicaSlotStatusLabel(ResourceReplicaSlotState? state) =>
        state?.Status switch
        {
            ResourceReplicaSlotReconciliationStatus.Unhealthy => "Unhealthy",
            ResourceReplicaSlotReconciliationStatus.Repairing => "Repairing",
            ResourceReplicaSlotReconciliationStatus.Repaired => "Repaired",
            ResourceReplicaSlotReconciliationStatus.RepairFailed => "Repair failed",
            ResourceReplicaSlotReconciliationStatus.Materialized => "Reconciled",
            null => "Not reported",
            _ => "Unknown"
        };

    public static string GetReplicaSlotStateDetail(ResourceReplicaSlotState state)
    {
        if (!string.IsNullOrWhiteSpace(state.LastResult))
        {
            return state.LastResult;
        }

        if (!string.IsNullOrWhiteSpace(state.Detail))
        {
            return state.Detail;
        }

        return state.ObservedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    }

    public static int GetReplicaCount(Resource? resource)
    {
        if (resource is null)
        {
            return 1;
        }

        return TryGetReplicaCount(resource, ResourceAttributeNames.DeploymentRequestedReplicaSlots) ??
            TryGetReplicaCount(resource, ResourceAttributeNames.DeploymentRequestedReplicas) ??
            TryGetReplicaCount(resource, ResourceAttributeNames.ContainerReplicas) ??
            1;
    }

    private static int? TryGetReplicaCount(Resource resource, string attributeName) =>
        resource.ResourceAttributes.TryGetValue(attributeName, out var value) &&
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
            ? Math.Max(1, count)
            : null;
}

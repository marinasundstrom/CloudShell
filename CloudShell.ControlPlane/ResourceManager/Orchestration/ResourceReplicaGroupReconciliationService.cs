using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceManager.Deployment;
using System.Collections.Concurrent;
using System.Globalization;

namespace CloudShell.ControlPlane.ResourceManager.Orchestration;

// Lifecycle commands and the background poller run in different service scopes.
public sealed class ResourceReplicaRepairCoordination
{
    internal ConcurrentDictionary<string, int> SuppressionCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal ConcurrentDictionary<string, SemaphoreSlim> Gates { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ResourceReplicaGroupReconciliationService(
    ResourceOrchestrationService orchestration,
    IResourceManagerStore resourceManager,
    IResourceReplicaGroupReconciliationStore reconciliationStore,
    IResourceOrchestratorDeploymentStore? deploymentStore = null,
    IResourceEventSink? resourceEvents = null,
    IEnumerable<IResourceReplicaSlotMaterializationProvider>? materializationProviders = null,
    ResourceReplicaRepairCoordination? coordination = null)
{
    private const string ReplicaManagementTriggeredBy = "replica-management";
    private readonly IReadOnlyList<IResourceReplicaSlotMaterializationProvider> materializationProviders =
        (materializationProviders ?? []).ToArray();
    private readonly ResourceReplicaRepairCoordination repairs = coordination ?? new();

    public Task<IReadOnlyList<ResourceReplicaSlotState>> ListReplicaSlotStatesAsync(
        ResourceReplicaSlotStateQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        query ??= new ResourceReplicaSlotStateQuery();
        var states = reconciliationStore
            .ListRuntimeStates(query.ResourceId)
            .Where(state => query.SlotOrdinal is null || state.SlotOrdinal == query.SlotOrdinal.Value)
            .Where(state => string.IsNullOrWhiteSpace(query.ReplicaGroupId) ||
                string.Equals(state.ReplicaGroupId, query.ReplicaGroupId, StringComparison.OrdinalIgnoreCase))
            .Select(ToReplicaSlotState)
            .Where(state => query.Status is null || state.Status == query.Status.Value)
            .OrderBy(state => state.ResourceId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(state => state.SlotOrdinal)
            .Take(Math.Clamp(query.MaxRecords, 1, 1000))
            .ToArray();

        return Task.FromResult<IReadOnlyList<ResourceReplicaSlotState>>(states);
    }

    public void ClearReplicaSlotStates(string resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
        {
            return;
        }

        reconciliationStore.ClearResource(resourceId);
    }

    public async ValueTask<IDisposable> SuppressReplicaSlotRepairAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
        {
            return NoopDisposable.Instance;
        }

        var key = resourceId.Trim();
        var gate = repairs.Gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        repairs.SuppressionCounts.AddOrUpdate(key, 1, (_, count) => count + 1);
        return new RepairSuppression(this, key, gate);
    }

    public void ObserveUnhealthyReplicaSlot(
        Resource resource,
        int slotOrdinal,
        string? detail = null,
        string? triggeredBy = null)
    {
        ArgumentNullException.ThrowIfNull(resource);
        if (slotOrdinal < 1)
        {
            return;
        }

        if (!IsReplicaRepairEligible(resource))
        {
            return;
        }

        reconciliationStore.Enqueue(new ResourceReplicaSlotReconciliationRequest(
            resource.Id,
            slotOrdinal,
            detail,
            DateTimeOffset.UtcNow,
            triggeredBy));
    }

    public async Task ProcessPendingAsync(
        int maxCount = 32,
        CancellationToken cancellationToken = default)
    {
        await ObserveMissingMaterializedReplicaSlotsAsync(cancellationToken);

        foreach (var request in reconciliationStore.DequeuePending(maxCount))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var repairGate = TryEnterReplicaSlotRepair(request.ResourceId);
            if (repairGate is null) continue;

            // Read state after acquiring the gate so a completed stop cannot leave a stale Running snapshot.
            var resource = resourceManager.GetResource(request.ResourceId);
            if (resource is null || !IsReplicaRepairEligible(resource))
            {
                reconciliationStore.DeleteRuntimeState(request.ResourceId, request.SlotOrdinal);
                continue;
            }

            var startedAt = DateTimeOffset.UtcNow;
            var activeGroup = ResolveActiveReplicaGroup(request);
            var currentState = reconciliationStore.GetRuntimeState(request.ResourceId, request.SlotOrdinal) ??
                new ResourceReplicaSlotRuntimeState(
                    request.ResourceId,
                    request.SlotOrdinal,
                    ResourceReplicaSlotRuntimeStatus.Unhealthy,
                    request.Detail,
                    request.ObservedAt,
                    TriggeredBy: request.TriggeredBy,
                    ObservationCount: 1);
            var policy = activeGroup?.ReplicaGroup.EffectiveManagementPolicy ??
                ResourceOrchestratorReplicaManagementPolicy.Default;
            var failureThreshold = Math.Max(1, policy.FailureThreshold);
            var maxAttempts = Math.Max(1, policy.MaxAttempts);

            if (currentState.AttemptCount >= maxAttempts)
            {
                var message =
                    $"Replica slot {request.SlotOrdinal.ToString(CultureInfo.InvariantCulture)} repair exhausted after {currentState.AttemptCount.ToString(CultureInfo.InvariantCulture)} attempt{Pluralize(currentState.AttemptCount)}.";
                reconciliationStore.SetRuntimeState(currentState with
                {
                    Status = ResourceReplicaSlotRuntimeStatus.RepairFailed,
                    Detail = request.Detail ?? currentState.Detail,
                    ServiceId = activeGroup?.ServiceId ?? currentState.ServiceId,
                    ReplicaGroupId = activeGroup?.ReplicaGroup.Id ?? currentState.ReplicaGroupId,
                    RuntimeRevisionId = activeGroup?.ReplicaGroup.RuntimeRevisionId ?? currentState.RuntimeRevisionId,
                    LastCompletedAt = DateTimeOffset.UtcNow,
                    TriggeredBy = request.TriggeredBy ?? currentState.TriggeredBy,
                    LastResult = message
                });
                resourceEvents?.Append(new ResourceEvent(
                    request.ResourceId,
                    ResourceEventTypes.Events.ReplicaManagement.ReconciliationExhausted,
                    message,
                    DateTimeOffset.UtcNow,
                    request.TriggeredBy,
                    ResourceSignalSeverity.Error));
                continue;
            }

            if (currentState.ObservationCount < failureThreshold)
            {
                var message =
                    $"Replica slot {request.SlotOrdinal.ToString(CultureInfo.InvariantCulture)} has {currentState.ObservationCount.ToString(CultureInfo.InvariantCulture)}/{failureThreshold.ToString(CultureInfo.InvariantCulture)} unhealthy observations before repair.";
                reconciliationStore.SetRuntimeState(currentState with
                {
                    Status = ResourceReplicaSlotRuntimeStatus.Unhealthy,
                    Detail = request.Detail ?? currentState.Detail,
                    ServiceId = activeGroup?.ServiceId ?? currentState.ServiceId,
                    ReplicaGroupId = activeGroup?.ReplicaGroup.Id ?? currentState.ReplicaGroupId,
                    RuntimeRevisionId = activeGroup?.ReplicaGroup.RuntimeRevisionId ?? currentState.RuntimeRevisionId,
                    TriggeredBy = request.TriggeredBy ?? currentState.TriggeredBy,
                    LastResult = message
                });
                resourceEvents?.Append(new ResourceEvent(
                    request.ResourceId,
                    ResourceEventTypes.Events.ReplicaManagement.ReconciliationDeferred,
                    message,
                    DateTimeOffset.UtcNow,
                    request.TriggeredBy,
                    ResourceSignalSeverity.Warning));
                continue;
            }

            reconciliationStore.SetRuntimeState(currentState with
            {
                Status = ResourceReplicaSlotRuntimeStatus.Repairing,
                Detail = request.Detail ?? currentState.Detail,
                ServiceId = activeGroup?.ServiceId ?? currentState.ServiceId,
                ReplicaGroupId = activeGroup?.ReplicaGroup.Id ?? currentState.ReplicaGroupId,
                RuntimeRevisionId = activeGroup?.ReplicaGroup.RuntimeRevisionId ?? currentState.RuntimeRevisionId,
                LastAttemptedAt = startedAt,
                AttemptCount = currentState.AttemptCount + 1,
                TriggeredBy = request.TriggeredBy ?? currentState.TriggeredBy
            });

            try
            {
                var result = await orchestration.ReconcileReplicaSlotAsync(
                    resource,
                    request.SlotOrdinal,
                    request.Detail,
                    cancellationToken,
                    request.TriggeredBy);
                reconciliationStore.SetRuntimeState(currentState with
                {
                    Status = ResourceReplicaSlotRuntimeStatus.Repaired,
                    Detail = request.Detail ?? currentState.Detail,
                    ServiceId = activeGroup?.ServiceId ?? currentState.ServiceId,
                    ReplicaGroupId = activeGroup?.ReplicaGroup.Id ?? currentState.ReplicaGroupId,
                    RuntimeRevisionId = activeGroup?.ReplicaGroup.RuntimeRevisionId ?? currentState.RuntimeRevisionId,
                    LastAttemptedAt = startedAt,
                    LastCompletedAt = DateTimeOffset.UtcNow,
                    AttemptCount = currentState.AttemptCount + 1,
                    TriggeredBy = request.TriggeredBy ?? currentState.TriggeredBy,
                    LastResult = result.Message,
                    ObservationCount = 0
                });
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                reconciliationStore.SetRuntimeState(currentState with
                {
                    Status = ResourceReplicaSlotRuntimeStatus.RepairFailed,
                    Detail = request.Detail ?? currentState.Detail,
                    ServiceId = activeGroup?.ServiceId ?? currentState.ServiceId,
                    ReplicaGroupId = activeGroup?.ReplicaGroup.Id ?? currentState.ReplicaGroupId,
                    RuntimeRevisionId = activeGroup?.ReplicaGroup.RuntimeRevisionId ?? currentState.RuntimeRevisionId,
                    LastAttemptedAt = startedAt,
                    LastCompletedAt = DateTimeOffset.UtcNow,
                    AttemptCount = currentState.AttemptCount + 1,
                    TriggeredBy = request.TriggeredBy ?? currentState.TriggeredBy,
                    LastResult = exception.Message
                });
                resourceEvents?.Append(new ResourceEvent(
                    request.ResourceId,
                    ResourceEventTypes.Events.ReplicaManagement.ReconciliationFailed,
                    $"Replica slot {request.SlotOrdinal.ToString(CultureInfo.InvariantCulture)} reconciliation failed: {exception.Message}",
                    DateTimeOffset.UtcNow,
                    request.TriggeredBy,
                    ResourceSignalSeverity.Error));
            }
        }
    }

    private async Task ObserveMissingMaterializedReplicaSlotsAsync(CancellationToken cancellationToken)
    {
        if (deploymentStore is null)
        {
            return;
        }

        foreach (var record in deploymentStore.List(new ResourceOrchestratorDeploymentQuery(MaxRecords: 1_000)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (record.Status != ResourceOrchestratorDeploymentStatus.Active ||
                record.ReplicaGroup is not { } replicaGroup)
            {
                continue;
            }

            using var observationGate = TryEnterReplicaSlotRepair(record.SourceResourceId);
            if (observationGate is null) continue;

            var resource = resourceManager.GetResource(record.SourceResourceId);
            if (resource is null ||
                !IsReplicaRepairEligible(resource))
            {
                continue;
            }

            var materializationProvider = materializationProviders.FirstOrDefault(provider =>
                provider.CanGetMaterializedReplicaSlots(resource, replicaGroup));
            if (materializationProvider is null)
            {
                continue;
            }

            var materializedSlots = await materializationProvider.GetMaterializedReplicaSlotsAsync(
                resource,
                replicaGroup,
                cancellationToken);
            foreach (var slot in replicaGroup.Slots.Where(slot => slot.IsOccupied))
            {
                if (materializedSlots.Contains(slot.Ordinal))
                {
                    continue;
                }

                ObserveUnhealthyReplicaSlot(
                    resource,
                    slot.Ordinal,
                    $"Replica group '{replicaGroup.Id}' slot {slot.Ordinal.ToString(CultureInfo.InvariantCulture)}/{slot.SlotCount.ToString(CultureInfo.InvariantCulture)} has no materialized runtime resource.",
                    ReplicaManagementTriggeredBy);
            }
        }
    }

    private static string Pluralize(int count) =>
        count == 1 ? string.Empty : "s";

    private bool IsReplicaRepairEligible(Resource resource) =>
        !IsReplicaRepairSuppressed(resource.Id) &&
        resource.State is ResourceState.Running or ResourceState.Degraded;

    private bool IsReplicaRepairSuppressed(string resourceId) =>
        !string.IsNullOrWhiteSpace(resourceId) &&
        repairs.SuppressionCounts.TryGetValue(resourceId, out var count) &&
        count > 0;

    private IDisposable? TryEnterReplicaSlotRepair(string resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
        {
            return null;
        }

        var gate = repairs.Gates.GetOrAdd(resourceId.Trim(), _ => new SemaphoreSlim(1, 1));
        return gate.Wait(0)
            ? new RepairGate(gate)
            : null;
    }

    private void ReleaseReplicaSlotRepairSuppression(string resourceId)
    {
        while (repairs.SuppressionCounts.TryGetValue(resourceId, out var count))
        {
            if (count <= 1)
            {
                if (repairs.SuppressionCounts.TryUpdate(resourceId, 0, count))
                {
                    return;
                }
            }
            else if (repairs.SuppressionCounts.TryUpdate(resourceId, count - 1, count))
            {
                return;
            }
        }
    }

    private sealed class RepairSuppression(
        ResourceReplicaGroupReconciliationService owner,
        string resourceId,
        SemaphoreSlim gate) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                owner.ReleaseReplicaSlotRepairSuppression(resourceId);
                gate.Release();
            }
        }
    }

    private sealed class RepairGate(SemaphoreSlim gate) : IDisposable
    {
        private int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                gate.Release();
            }
        }
    }

    private sealed class NoopDisposable : IDisposable
    {
        public static NoopDisposable Instance { get; } = new();

        public void Dispose()
        {
        }
    }

    private static ResourceReplicaSlotState ToReplicaSlotState(
        ResourceReplicaSlotRuntimeState state) =>
        new(
            state.ResourceId,
            state.SlotOrdinal,
            state.ServiceId,
            state.ReplicaGroupId,
            state.RuntimeRevisionId,
            ToPublicStatus(state.Status),
            state.Detail,
            state.ObservedAt,
            state.LastAttemptedAt,
            state.LastCompletedAt,
            state.AttemptCount,
            state.TriggeredBy,
            state.LastResult);

    private static ResourceReplicaSlotReconciliationStatus ToPublicStatus(
        ResourceReplicaSlotRuntimeStatus status) =>
        status switch
        {
            ResourceReplicaSlotRuntimeStatus.Unhealthy => ResourceReplicaSlotReconciliationStatus.Unhealthy,
            ResourceReplicaSlotRuntimeStatus.Repairing => ResourceReplicaSlotReconciliationStatus.Repairing,
            ResourceReplicaSlotRuntimeStatus.Repaired => ResourceReplicaSlotReconciliationStatus.Repaired,
            ResourceReplicaSlotRuntimeStatus.RepairFailed => ResourceReplicaSlotReconciliationStatus.RepairFailed,
            ResourceReplicaSlotRuntimeStatus.Materialized => ResourceReplicaSlotReconciliationStatus.Materialized,
            _ => ResourceReplicaSlotReconciliationStatus.Unhealthy
        };

    private ActiveReplicaGroup? ResolveActiveReplicaGroup(
        ResourceReplicaSlotReconciliationRequest request)
    {
        if (deploymentStore is null)
        {
            return null;
        }

        var record = deploymentStore
            .List(new ResourceOrchestratorDeploymentQuery(
                SourceResourceId: request.ResourceId,
                MaxRecords: 1000))
            .Where(record =>
                record.Status == ResourceOrchestratorDeploymentStatus.Active &&
                record.ReplicaGroup is not null)
            .OrderByDescending(record => record.CompletedAt ?? record.StartedAt)
            .FirstOrDefault();

        return record?.ReplicaGroup is null
            ? null
            : new ActiveReplicaGroup(record.ServiceId, record.ReplicaGroup);
    }

    private sealed record ActiveReplicaGroup(
        string ServiceId,
        ResourceOrchestratorReplicaGroup ReplicaGroup);
}

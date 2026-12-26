using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Notifications;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Usage;
using System.Text.Json;
using ResourceDefinitionTemplate = CloudShell.ResourceModel.ResourceTemplate;
using ResourceDefinitionValidationResult = CloudShell.ResourceModel.ResourceDefinitionValidationResult;

namespace CloudShell.Abstractions.ControlPlane;

public interface IControlPlane :
    IAdministrationManager,
    ILifecycleEventManager,
    IResourceManager,
    IResourceTemplateManager,
    IResourceEventManager,
    IResourceDeploymentManager,
    IResourceReplicaSlotStateManager,
    ICloudShellNotificationManager,
    ILogManager,
    ITraceManager,
    IMetricManager,
    IUsageManager,
    IResourceHealthManager,
    IResourceRecoveryManager,
    IResourceMonitoringManager,
    IDeploymentArtifactManager;

public interface IResourceManager
{
    event EventHandler<ResourceChangeNotification>? ResourcesChanged;

    Task<IReadOnlyList<ResourceGroup>> ListResourceGroupsAsync(
        CancellationToken cancellationToken = default);

    Task<ResourceGroup?> GetResourceGroupForResourceAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceGroup> CreateResourceGroupAsync(
        CreateResourceGroupCommand command,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Resource>> ListAvailableResourcesAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Resource>> ListResourcesAsync(
        ResourceQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<Resource?> GetResourceAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    /// <summary>Returns the current caller's access or null for hidden, missing or unsupported resources.</summary>
    Task<ResourceEffectiveAccess?> GetEffectiveAccessAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<ResourceEffectiveAccess?>(null);

    /// <summary>Inspect a directory principal on one readable resource within the caller's inspection scope.</summary>
    Task<ResourceEffectiveAccess?> InspectResourceAccessAsync(
        string resourceId, string identifier, CancellationToken cancellationToken = default) =>
        Task.FromResult<ResourceEffectiveAccess?>(null);

    /// <summary>Change one directory principal's read and lifecycle assignment on a registered resource.</summary>
    Task<OperatorAccessChange?> SetOperatorAccessAsync(string resourceId, string identifier, bool grant,
        CancellationToken cancellationToken = default) => Task.FromResult<OperatorAccessChange?>(null);

    /// <summary>Change an operator assignment covering the registered members of one resource group.</summary>
    Task<OperatorAccessChange?> SetGroupOperatorAccessAsync(string groupId, string identifier, bool grant,
        CancellationToken cancellationToken = default) => Task.FromResult<OperatorAccessChange?>(null);

    Task<OperatorAssignmentReview?> ReviewOperatorAssignmentsAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<OperatorAssignmentReview?>(null);

    Task<OperatorAccessChange?> RevokeOperatorAssignmentAsync(Guid assignmentId, OperatorAssignmentIssue issue,
        CancellationToken cancellationToken = default) => Task.FromResult<OperatorAccessChange?>(null);

    Task<IReadOnlyList<Resource>> ListResourceChildrenAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ResourceRegistration>> ListResourceRegistrationsAsync(
        CancellationToken cancellationToken = default);

    Task<ResourceRegistration?> GetResourceRegistrationAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task CreateResourceAsync(
        CreateResourceCommand command,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, ResourceOperationCapabilities>> GetResourceOperationCapabilitiesAsync(
        IReadOnlyList<string> resourceIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ResourcePrincipal>> QueryResourcePrincipalsAsync(
        ResourcePrincipalQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ResourcePermissionGrant>> ListResourcePermissionGrantsAsync(
        ResourcePermissionGrantQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ResourcePermissionGrantStatus>> ListResourcePermissionGrantStatusesAsync(
        ResourcePermissionGrantQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<ResourcePermissionEvaluation> EvaluateResourcePermissionGrantAsync(
        ResourceIdentityReference identity,
        string targetResourceId,
        string permission,
        CancellationToken cancellationToken = default);

    Task GrantResourcePermissionAsync(
        GrantResourcePermissionCommand command,
        CancellationToken cancellationToken = default);

    Task RevokeResourcePermissionAsync(
        RevokeResourcePermissionCommand command,
        CancellationToken cancellationToken = default);

    Task<ResourceIdentityProvisioningResult> ProvisionResourceIdentityAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceIdentityProvisioningStatusResult> GetResourceIdentityProvisioningStatusAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceIdentityProviderSetupResult> SetupResourceIdentityProviderAsync(
        string providerId,
        CancellationToken cancellationToken = default);

    Task RegisterResourceAsync(
        RegisterResourceCommand command,
        CancellationToken cancellationToken = default);

    Task RemoveResourceRegistrationAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task AssignResourceGroupAsync(
        AssignResourceGroupCommand command,
        CancellationToken cancellationToken = default);

    Task SetResourceDependenciesAsync(
        SetResourceDependenciesCommand command,
        CancellationToken cancellationToken = default);

    Task SetResourceTagsAsync(SetResourceTagsCommand command, CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException("This manager does not support resource tags."));

    Task SetResourceIdentityAsync(
        SetResourceIdentityCommand command,
        CancellationToken cancellationToken = default);

    Task<ResourceProcedureResult> DeleteResourceAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceProcedureResult> ExecuteResourceActionAsync(
        ExecuteResourceActionCommand command,
        CancellationToken cancellationToken = default);

    Task<ResourceProcedureResult> UpdateResourceImageAsync(
        UpdateResourceImageCommand command,
        CancellationToken cancellationToken = default);

    Task<ResourceProcedureResult> UpdateResourceReplicasAsync(
        UpdateResourceReplicasCommand command,
        CancellationToken cancellationToken = default);
}

public interface IResourceTemplateManager
{
    Task<ResourceDefinitionSchemaCatalogSnapshot> GetResourceDefinitionSchemaCatalogAsync(
        CancellationToken cancellationToken = default);

    Task<ResourceTemplateExportResult> ExportResourceTemplateAsync(
        ResourceTemplateExportRequest request,
        CancellationToken cancellationToken = default);

    Task<ResourceTemplatePreview> PreviewResourceTemplateAsync(
        ResourceTemplateApplyRequest request,
        CancellationToken cancellationToken = default);

    Task<ResourceTemplateApplyResult> ApplyResourceTemplateAsync(
        ResourceTemplateApplyRequest request,
        CancellationToken cancellationToken = default);

    Task<ResourceTemplateApplyResult> ApplyResourceTemplateAsync(
        ResourceDefinitionTemplate template,
        CancellationToken cancellationToken = default) =>
        ApplyResourceTemplateAsync(
            new ResourceTemplateApplyRequest(template),
            cancellationToken);
}

public interface IDeploymentArtifactManager
{
    Task<DeploymentArtifactStoreStatus> GetDeploymentArtifactStoreStatusAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DeploymentArtifactLayoutDescriptor>> ListDeploymentArtifactLayoutsAsync(
        string resourceId,
        DeploymentArtifactLayoutQuery query,
        CancellationToken cancellationToken = default);

    Task<DeploymentArtifactUploadSession> CreateDeploymentArtifactUploadSessionAsync(
        CreateDeploymentArtifactUploadSessionCommand command,
        CancellationToken cancellationToken = default);

    Task UploadDeploymentArtifactContentAsync(
        string resourceId,
        string uploadId,
        Stream content,
        CancellationToken cancellationToken = default);

    Task<DeploymentArtifactRevision> CompleteDeploymentArtifactUploadAsync(
        string resourceId,
        CompleteDeploymentArtifactUploadCommand command,
        CancellationToken cancellationToken = default);

    Task<DeploymentArtifactRevision?> GetDeploymentArtifactRevisionAsync(
        string resourceId,
        string artifactId,
        string revisionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DeploymentArtifactRevision>> ListDeploymentArtifactRevisionsAsync(
        string resourceId,
        string artifactId,
        CancellationToken cancellationToken = default);

    Task<ResourceDefinitionValidationResult> ValidateDeploymentArtifactAsync(
        string resourceId,
        ValidateDeploymentArtifactCommand command,
        CancellationToken cancellationToken = default);
}

public interface ILogManager
{
    Task<IReadOnlyList<LogSource>> ListLogSourcesAsync(
        LogQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<LogSource?> GetLogSourceAsync(
        string logSourceId,
        CancellationToken cancellationToken = default);

    ValueTask<ILogSession?> OpenLogSessionAsync(
        LogSessionOptions options,
        CancellationToken cancellationToken = default);
}

public interface IResourceEventManager
{
    Task<IReadOnlyList<ResourceEvent>> ListResourceEventsAsync(
        ResourceEventQuery? query = null,
        CancellationToken cancellationToken = default);
}

public interface IResourceDeploymentManager
{
    Task<ResourceDeploymentRevision?> GetDeploymentRevisionAsync(
        string resourceId, CancellationToken cancellationToken = default) =>
        Task.FromResult<ResourceDeploymentRevision?>(null);

    Task<IReadOnlyList<ResourceDeploymentRecord>> ListResourceDeploymentsAsync(
        ResourceDeploymentQuery? query = null,
        CancellationToken cancellationToken = default);
}

public interface ICloudShellNotificationManager
{
    event EventHandler<CloudShellNotificationsChangedEventArgs>? NotificationsChanged;

    Task<IReadOnlyList<CloudShellNotificationInstance>> ListNotificationsAsync(
        CloudShellNotificationQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<CloudShellNotificationInstance> CreateNotificationAsync(
        CreateCloudShellNotificationCommand command,
        CancellationToken cancellationToken = default);

    Task AcknowledgeNotificationAsync(
        string notificationId,
        CancellationToken cancellationToken = default);

    Task HandleNotificationActionAsync(
        string notificationId,
        string actionId,
        CancellationToken cancellationToken = default);

    Task DismissNotificationAsync(
        string notificationId,
        CancellationToken cancellationToken = default);
}

public interface IResourceReplicaSlotStateManager
{
    Task<IReadOnlyList<ResourceReplicaSlotState>> ListReplicaSlotStatesAsync(
        ResourceReplicaSlotStateQuery? query = null,
        CancellationToken cancellationToken = default);
}

public interface ITraceManager
{
    Task<IReadOnlyList<TraceSpan>> ListTraceSpansAsync(
        TraceQuery? query = null,
        CancellationToken cancellationToken = default);

    Task IngestTraceSpansAsync(
        IEnumerable<TraceSpan> spans,
        CancellationToken cancellationToken = default);
}

public interface IMetricManager
{
    Task<IReadOnlyList<MetricPoint>> ListMetricPointsAsync(
        MetricQuery? query = null,
        CancellationToken cancellationToken = default);

    Task IngestMetricPointsAsync(
        IEnumerable<MetricPoint> points,
        CancellationToken cancellationToken = default);
}

public interface IUsageManager
{
    Task<IReadOnlyList<UsageSample>> ListUsageSamplesAsync(
        UsageQuery? query = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UsageStatistic>> ListUsageStatisticsAsync(
        UsageStatisticsQuery? query = null,
        CancellationToken cancellationToken = default);

    Task RecordUsageSamplesAsync(
        IEnumerable<UsageSample> samples,
        CancellationToken cancellationToken = default);
}

public interface IResourceHealthManager
{
    Task<IReadOnlyDictionary<string, ResourceHealthSummary>> ListResourceHealthAsync(
        CancellationToken cancellationToken = default);

    Task<ResourceHealthSummary?> GetResourceHealthAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ResourceHealthSummary>> ListResourceHealthSnapshotsAsync(
        string resourceId,
        int maxSnapshots = 100,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, ResourceHealthSummary>> RefreshResourceHealthAsync(
        CancellationToken cancellationToken = default);

    Task<ResourceHealthSummary?> RefreshResourceHealthAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public interface IResourceMonitoringManager
{
    Task<bool> HasResourceMonitoringAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceMonitoringSnapshot?> GetResourceMonitoringAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public interface IResourceRecoveryManager
{
    Task<ResourceRecoveryPolicy?> GetResourceRecoveryPolicyAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceRecoveryPolicy> SetResourceRecoveryPolicyAsync(
        string resourceId,
        ResourceRecoveryPolicy policy,
        CancellationToken cancellationToken = default);

    Task ClearResourceRecoveryPolicyAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceRecoveryStatus?> GetResourceRecoveryStatusAsync(
        string resourceId,
        CancellationToken cancellationToken = default);

    Task<ResourceRecoveryStatus?> RefreshResourceRecoveryAsync(
        string resourceId,
        CancellationToken cancellationToken = default);
}

public sealed record ResourceQuery(
    string? ResourceGroupId = null,
    string? ParentResourceId = null,
    string? ResourceType = null,
    bool? IsRegistered = null,
    ResourceClass? ResourceClass = null,
    ResourceState? State = null,
    string? Provider = null,
    string? Filter = null);

public sealed record ResourceDeploymentQuery(
    string? SourceResourceId = null,
    string? DeploymentId = null,
    string? OrchestratorId = null,
    int MaxRecords = 200);

public sealed record ResourceDeploymentRecord(
    string DeploymentId,
    string OrchestratorId,
    string SourceResourceId,
    string ServiceId,
    string RuntimeRevisionId,
    ResourceOrchestratorDeploymentStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt = null,
    string? TriggeredBy = null,
    string? Cause = null,
    string? Message = null,
    string? Error = null,
    string? EnvironmentRevisionId = null,
    int? EnvironmentRevisionNumber = null,
    DateTimeOffset? EnvironmentRevisionCreatedAt = null,
    ResourceOrchestratorRevisionStatus? EnvironmentRevisionStatus = null,
    string? BasedOnEnvironmentRevisionId = null,
    string? ProvisionedBy = null,
    ResourceOrchestratorReplicaGroup? ReplicaGroup = null,
    ResourceOrchestratorDeploymentDefinition? Definition = null);

public sealed record ResourceReplicaSlotStateQuery(
    string? ResourceId = null,
    int? SlotOrdinal = null,
    string? ReplicaGroupId = null,
    ResourceReplicaSlotReconciliationStatus? Status = null,
    int MaxRecords = 200);

public sealed record ResourceReplicaSlotState(
    string ResourceId,
    int SlotOrdinal,
    string? ServiceId,
    string? ReplicaGroupId,
    string? RuntimeRevisionId,
    ResourceReplicaSlotReconciliationStatus Status,
    string? Detail,
    DateTimeOffset ObservedAt,
    DateTimeOffset? LastAttemptedAt = null,
    DateTimeOffset? LastCompletedAt = null,
    int AttemptCount = 0,
    string? TriggeredBy = null,
    string? LastResult = null);

public enum ResourceReplicaSlotReconciliationStatus
{
    Unhealthy,
    Repairing,
    Repaired,
    RepairFailed,
    Materialized
}

public sealed record ResourcePrincipalQuery(
    string? SearchText = null,
    IReadOnlySet<ResourcePrincipalKind>? Kinds = null,
    string? ProviderId = null,
    int? Limit = null)
{
    public string? SearchText { get; init; } =
        string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim();

    public string? ProviderId { get; init; } =
        string.IsNullOrWhiteSpace(ProviderId) ? null : ProviderId.Trim();

    public IReadOnlySet<ResourcePrincipalKind> PrincipalKinds => Kinds ?? new HashSet<ResourcePrincipalKind>();
}

public sealed record ResourcePermissionGrantQuery(
    ResourcePrincipalReference? Principal = null,
    string? TargetResourceId = null,
    string? Permission = null);

public sealed record GrantResourcePermissionCommand
{
    public GrantResourcePermissionCommand(
        ResourcePrincipalReference principal,
        string targetResourceId,
        string permission)
    {
        Principal = principal;
        TargetResourceId = targetResourceId;
        Permission = permission;
    }

    public ResourcePrincipalReference Principal { get; init; }

    public string TargetResourceId { get; init; }

    public string Permission { get; init; }
}

public sealed record RevokeResourcePermissionCommand
{
    public RevokeResourcePermissionCommand(
        ResourcePrincipalReference principal,
        string targetResourceId,
        string permission)
    {
        Principal = principal;
        TargetResourceId = targetResourceId;
        Permission = permission;
    }

    public ResourcePrincipalReference Principal { get; init; }

    public string TargetResourceId { get; init; }

    public string Permission { get; init; }
}

public sealed record ResourceChangeNotification(
    ResourceChangeKind Kind,
    string? ResourceId = null,
    string? ActionId = null,
    IReadOnlyList<string>? AffectedResourceIds = null)
{
    public IReadOnlyList<string> Resources =>
        AffectedResourceIds ?? [];
}

public enum ResourceChangeKind
{
    ResourceCreated,
    ResourceRegistered,
    ResourceRegistrationRemoved,
    ResourceGroupAssigned,
    ResourceDependenciesChanged,
    ResourcePermissionGrantsChanged,
    ResourceDeleted,
    ResourceActionStarted,
    ResourceActionExecuted,
    ResourceActionFailed,
    ResourceImageUpdated,
    ResourceReplicasUpdated,
    ResourceIdentityChanged,
    ResourceTagsChanged
}

public sealed record LogQuery(
    string? ResourceId = null,
    string? ArtifactId = null,
    LogSourceKind? SourceKind = null);

public sealed record TraceQuery(
    string? ResourceId = null,
    string? TraceId = null,
    int MaxSpans = 200,
    TelemetryScope? Scope = null);

public sealed record CreateResourceGroupCommand(
    string Name,
    string Description);

public sealed record CreateResourceCommand(
    string ProviderId,
    string ResourceType,
    string ResourceId,
    string Name,
    JsonElement Configuration,
    string? ResourceGroupId = null,
    ResourceClass? ResourceClass = null,
    IReadOnlyDictionary<string, string>? Attributes = null,
    bool StartAfterCreate = false,
    IReadOnlyDictionary<string, string>? Tags = null)
{
    private static readonly IReadOnlyDictionary<string, string> EmptyAttributes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> ResourceAttributes => Attributes ?? EmptyAttributes;
}

public sealed record RegisterResourceCommand(
    string ProviderId,
    string ResourceId,
    string? ResourceGroupId = null,
    IReadOnlyList<string>? DependsOn = null);

public sealed record AssignResourceGroupCommand(
    string ResourceId,
    string? ResourceGroupId,
    IReadOnlyList<string>? DependsOn = null);

public sealed record SetResourceDependenciesCommand(
    string ResourceId,
    IReadOnlyList<string> DependsOn);

public sealed record SetResourceTagsCommand(string ResourceId, IReadOnlyDictionary<string, string> Tags);

public sealed record SetResourceIdentityCommand(
    string ResourceId,
    ResourceIdentityBinding? Identity);

public sealed record ExecuteResourceActionCommand(
    string ResourceId,
    string ActionId,
    bool StartDependencies = false,
    bool IgnoreDependentWarning = false,
    string? TriggeredBy = null,
    ResourceIdentityReference? ActingIdentity = null,
    DependencyStartFailureBehavior? DependencyStartFailureBehavior = null,
    string? Cause = null);

public sealed record UpdateResourceImageCommand(
    string ResourceId,
    string Image,
    bool RestartIfRunning = true,
    string? TriggeredBy = null,
    int? RequestedReplicas = null);

public sealed record UpdateResourceReplicasCommand(
    string ResourceId,
    int Replicas,
    bool RestartIfRunning = true,
    string? TriggeredBy = null);

public sealed record ResourceOperationCapabilities(
    string ResourceId,
    bool CanManage,
    bool CanDelete,
    IReadOnlySet<string> ExecutableActionIds,
    IReadOnlyList<ResourceActionCapability> ResourceActionCapabilities)
{
    public static ResourceOperationCapabilities None(string resourceId) =>
        new(
            resourceId,
            false,
            false,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            []);

    public ResourceOperationCapabilities(
        string resourceId,
        bool canManage,
        bool canDelete,
        IReadOnlySet<string> executableActionIds)
        : this(
            resourceId,
            canManage,
            canDelete,
            executableActionIds,
            executableActionIds
                .Select(actionId => new ResourceActionCapability(actionId, true))
                .ToArray())
    {
    }

    public ResourceActionCapability? GetActionCapability(string actionId) =>
        ResourceActionCapabilities.FirstOrDefault(capability =>
            string.Equals(capability.ActionId, actionId, StringComparison.OrdinalIgnoreCase));

    public bool CanExecuteAction(string actionId) =>
        GetActionCapability(actionId)?.CanExecute ??
        ExecutableActionIds.Contains(actionId, StringComparer.OrdinalIgnoreCase);

    public string? GetActionUnavailableReason(string actionId) =>
        GetActionCapability(actionId)?.Reason;

    public bool CanStart => CanExecuteAction(ResourceActionIds.Start);

    public bool CanStop => CanExecuteAction(ResourceActionIds.Stop);

    public bool CanPause => CanExecuteAction(ResourceActionIds.Pause);

    public bool CanRestart => CanExecuteAction(ResourceActionIds.Restart);
}

public sealed record ResourceActionCapability(
    string ActionId,
    bool CanExecute,
    string? Reason = null);

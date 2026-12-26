using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Notifications;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using System.Text.Json;

namespace CloudShell.ControlPlane.Api;

public sealed record ResourceResponse(
    string Id,
    string Name,
    string? DisplayName,
    string Kind,
    string TypeId,
    ResourceClass ResourceClass,
    string Provider,
    string Region,
    ResourceState? State,
    IReadOnlyList<ResourceEndpointResponse> Endpoints,
    string PrimaryEndpoint,
    string Version,
    DateTimeOffset LastUpdated,
    IReadOnlyList<string> DependsOn,
    string? DetailRoute,
    string? ParentResourceId,
    ResourceGroupResponse? ResourceGroup,
    bool IsRegistered,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<ResourceLogSourceResponse> LogSources,
    IReadOnlyList<ResourceCapabilityResponse> Capabilities,
    IReadOnlyList<ResourceEndpointMappingResponse> EndpointMappings,
    IReadOnlyList<ResourceEndpointNetworkMappingResponse> EndpointNetworkMappings,
    IReadOnlyList<LoadBalancerEntrypointResponse> LoadBalancerEntrypoints,
    IReadOnlyList<LoadBalancerRouteResponse> LoadBalancerRoutes,
    ResourceIdentityBindingResponse? Identity,
    IReadOnlyDictionary<string, ResourceActionResponse> ResourceActions,
    ResourceSource Source = ResourceSource.User,
    ResourceManagementMode ManagementMode = ResourceManagementMode.UserManaged,
    ResourceVisibility Visibility = ResourceVisibility.Normal,
    string? OwnerResourceId = null,
    ResourceCleanupBehavior CleanupBehavior = ResourceCleanupBehavior.None,
    ResourceObservabilityResponse? Observability = null,
    IReadOnlyDictionary<string, string>? Tags = null,
    IReadOnlyDictionary<string, string>? SystemLabels = null);

public sealed record ResourceObservabilityResponse(
    bool Logs,
    bool Traces,
    bool Metrics,
    string? OtlpEndpoint,
    string? OtlpProtocol,
    string? OtlpHeaders,
    string? ServiceName,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<TelemetryScopeDescriptorResponse> Scopes,
    IReadOnlyList<TelemetrySourceDescriptorResponse> Sources);

public sealed record TelemetryScopeDescriptorResponse(
    string ScopeResourceId,
    string Name,
    string Kind,
    string? Description,
    string? DeploymentRevision,
    IReadOnlyDictionary<string, string> Attributes);

public sealed record TelemetrySourceDescriptorResponse(
    string Id,
    string Name,
    TelemetrySignalKind Signals,
    TelemetrySourceKind Kind,
    string? Endpoint,
    string? Protocol,
    string? Description,
    IReadOnlyList<TelemetryScopeDescriptorResponse> Scopes,
    IReadOnlyDictionary<string, string> Attributes);

public sealed record ResourceEndpointResponse(
    string Name,
    string Protocol,
    bool IsExternal,
    ResourceExposureScope Exposure,
    int? TargetPort);

public sealed record ResourceCapabilityResponse(
    string Id,
    IReadOnlyDictionary<string, string>? Metadata);

public sealed record ResourceLogSourceResponse(
    string Id,
    string Name,
    ResourceLogSourceKind Kind,
    LogFormat Format,
    LogStorageResponse Storage,
    LogSourceCapabilities Capabilities,
    string? Location,
    string? ProducerResourceId,
    string? Description,
    ResourceLogSourceOrigin Origin,
    LogSourceConfigurationResponse Configuration,
    ResourceLogSourcePurpose Purpose,
    LogSourceAvailability Availability);

public sealed record LogStorageResponse(LogStorageKind Kind);

public sealed record LogSourceConfigurationResponse(
    bool IsConfigurable,
    string? SchemaId);

public sealed record ResourceEndpointReferenceResponse(
    string ResourceId,
    string EndpointName);

public sealed record ResourceEndpointMappingResponse(
    string Id,
    string Name,
    ResourceEndpointReferenceResponse Source,
    ResourceEndpointReferenceResponse Target,
    string? NetworkResourceId,
    string? ProviderResourceId);

public sealed record ResourceEndpointNetworkMappingResponse(
    string Id,
    string Name,
    ResourceEndpointReferenceResponse Target,
    string Address,
    ResourceExposureScope Exposure,
    string? NetworkResourceId,
    string? ProviderResourceId,
    string? SourceEndpointName);

public sealed record LoadBalancerRouteResponse(
    string Id,
    string Name,
    LoadBalancerRouteKind Kind,
    string EntrypointName,
    LoadBalancerRouteMatchResponse Match,
    LoadBalancerRouteTargetResponse Target);

public sealed record LoadBalancerEntrypointResponse(
    string Name,
    ResourceEndpointProtocol Protocol,
    int Port,
    ResourceExposureScope Exposure,
    CertificateReferenceResponse? Certificate);

public sealed record CertificateReferenceResponse(
    string VaultResourceId,
    string CertificateName,
    string? Version);

public sealed record LoadBalancerRouteMatchResponse(
    string? Host,
    string? PathPrefix,
    int? Port);

public sealed record LoadBalancerRouteTargetResponse(
    string ResourceId,
    string? EndpointName,
    int? Port);

public sealed record ResourceActionResponse(
    string Id,
    string DisplayName,
    ResourceActionKind Kind,
    string? Description,
    string RequiredPermission,
    ResourceActionDisplayStyle DisplayStyle,
    ResourceActionIcon Icon,
    bool RequiresConfirmation,
    string Method,
    string Href);

public sealed record ResourceIdentityBindingResponse(
    ResourceIdentityBindingKind Kind,
    string? Name,
    string? ProviderId,
    string? Subject,
    IReadOnlyList<string> Scopes,
    IReadOnlyDictionary<string, string> Claims);

public sealed record ResourceIdentityReferenceResponse(
    string ResourceId,
    string? Name);

public sealed record ResourcePrincipalReferenceResponse(
    ResourcePrincipalKind Kind,
    string Id,
    string? DisplayName,
    string? ProviderId,
    string? SourceResourceId,
    string? SourceIdentityName);

public sealed record ResourcePrincipalResponse(
    ResourcePrincipalReferenceResponse Reference,
    string DisplayName,
    string? Description,
    IReadOnlyDictionary<string, string> Attributes);

public sealed record ResourcePermissionGrantResponse(
    ResourcePrincipalReferenceResponse Principal,
    string TargetResourceId,
    string Permission);

public sealed record ResourcePermissionGrantStatusResponse(
    ResourcePermissionGrantResponse Grant,
    ResourcePermissionGrantEffectivenessState State,
    string? Detail,
    string? ProviderId,
    DateTimeOffset? ObservedAt);

public sealed record InspectResourceAccessRequest(string Identifier);

public sealed record SetOperatorAccessRequest(string Identifier,
    [property: System.Text.Json.Serialization.JsonRequired] bool Grant);

public sealed record GrantResourcePermissionRequest(
    ResourcePrincipalReferenceResponse Principal,
    string TargetResourceId,
    string Permission);

public sealed record RevokeResourcePermissionRequest(
    ResourcePrincipalReferenceResponse Principal,
    string TargetResourceId,
    string Permission);

public sealed record ResourcePermissionEvaluationRequest(
    ResourceIdentityReferenceResponse Identity,
    string TargetResourceId,
    string Permission);

public sealed record ResourcePermissionEvaluationResponse(
    ResourceIdentityReferenceResponse Identity,
    ResourcePrincipalReferenceResponse Principal,
    string TargetResourceId,
    string Permission,
    bool IsAllowed,
    ResourcePermissionGrantResponse? Grant);

public sealed record ResourceIdentityProvisioningDiagnosticResponse(
    ResourceIdentityProvisioningDiagnosticSeverity Severity,
    string Message,
    ResourceIdentityReferenceResponse? Identity,
    string? ProviderId);

public sealed record ResourceIdentityProvisioningResponse(
    string ProviderId,
    IReadOnlyList<ResourceIdentityProvisioningDiagnosticResponse> Diagnostics);

public sealed record ResourceIdentityProviderSetupResponse(
    string ProviderId,
    IReadOnlyList<ResourceIdentityProvisioningDiagnosticResponse> Diagnostics);

public sealed record ResourceIdentityProvisioningStatusResponse(
    ResourceIdentityReferenceResponse Identity,
    ResourceIdentityProvisioningState State,
    string? Detail,
    DateTimeOffset? ObservedAt);

public sealed record ResourceIdentityProvisioningStatusResultResponse(
    string ProviderId,
    IReadOnlyList<ResourceIdentityProvisioningStatusResponse> Statuses,
    IReadOnlyList<ResourceIdentityProvisioningDiagnosticResponse> Diagnostics);

public sealed record ResourceGroupResponse(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> ResourceIds);

public sealed record ResourceRegistrationResponse(
    string ResourceId,
    string ProviderId,
    string? ResourceGroupId,
    DateTimeOffset RegisteredAt,
    IReadOnlyList<string> DependsOn,
    ResourceIdentityBindingResponse? Identity,
    IReadOnlyDictionary<string, string>? Tags = null);

public sealed record CreateResourceGroupRequest(
    string Name,
    string? Description);

public sealed record CreateResourceRequest(
    string ProviderId,
    string ResourceType,
    string ResourceId,
    string Name,
    JsonElement Configuration,
    string? ResourceGroupId,
    ResourceClass? ResourceClass = null,
    IReadOnlyDictionary<string, string>? Attributes = null,
    bool StartAfterCreate = false,
    IReadOnlyDictionary<string, string>? Tags = null);

public sealed record RegisterResourceRequest(
    string ProviderId,
    string ResourceId,
    string? ResourceGroupId,
    IReadOnlyList<string>? DependsOn);

public sealed record AssignResourceGroupRequest(
    string? ResourceGroupId,
    IReadOnlyList<string>? DependsOn = null);

public sealed record SetResourceDependenciesRequest(IReadOnlyList<string> DependsOn);

public sealed record SetResourceTagsRequest(IReadOnlyDictionary<string, string> Tags);

public sealed record SetResourceIdentityRequest(ResourceIdentityBindingResponse? Identity);

public sealed record CreateContainerAppDeploymentRequest(
    string Image,
    string? TriggeredBy = null,
    int? RequestedReplicas = null);

public sealed record UpdateResourceReplicasRequest(
    int Replicas,
    bool RestartIfRunning = true,
    string? TriggeredBy = null);

public sealed record ResourceOperationCapabilitiesRequest(IReadOnlyList<string> ResourceIds);

public sealed record ResourceOperationCapabilitiesResponse(
    string ResourceId,
    bool CanManage,
    bool CanDelete,
    IReadOnlySet<string> ExecutableActionIds,
    IReadOnlyList<ResourceActionCapabilityResponse> ResourceActionCapabilities);

public sealed record ResourceActionCapabilityResponse(
    string ActionId,
    bool CanExecute,
    string? Reason);

public sealed record ResourceProcedureResponse(
    string Message,
    bool RestartRequired = false,
    string? RestartResourceId = null,
    string? RestartMessage = null,
    bool RuntimeReconciliationRequired = false,
    string? RuntimeReconciliationResourceId = null,
    string? RuntimeReconciliationMessage = null,
    IReadOnlyList<ResourceProcedureSignalResponse>? Signals = null);

public sealed record ResourceProcedureSignalResponse(
    string Severity,
    string Message);

public sealed record DeploymentArtifactStoreStatusResponse(
    bool IsEnabled,
    string Kind,
    long MaxUploadBytes,
    IReadOnlyList<string> AllowedPackageKinds);

public sealed record DeploymentArtifactLayoutResponse(
    string ResourceTypeId,
    string Kind,
    string DisplayName,
    string Description,
    IReadOnlyList<string> PackageKinds,
    string? DefaultPackageKind,
    string? DefaultEntryPath,
    bool EntryPathRequired,
    bool IsDefault,
    IReadOnlyDictionary<string, string> Metadata);

public sealed record CreateDeploymentArtifactUploadSessionRequest(
    string ResourceType,
    string ResourceName,
    string PackageKind,
    string? FileName = null,
    long? ContentLength = null,
    string? ContentSha256 = null,
    string? ArtifactLayoutKind = null);

public sealed record DeploymentArtifactUploadSessionResponse(
    string UploadId,
    DateTimeOffset ExpiresAt,
    long MaxUploadBytes,
    IReadOnlyList<string> AllowedPackageKinds);

public sealed record CompleteDeploymentArtifactUploadRequest(
    string? ContentSha256 = null);

public sealed record DeploymentArtifactRevisionResponse(
    string ArtifactId,
    string RevisionId,
    string PackageKind,
    string ContentSha256,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    string? ArtifactLayoutKind = null,
    string SourceKind = DeploymentArtifactSourceKinds.UploadedArtifact,
    string? SourceVersion = null,
    bool CanRehydrate = false);

public sealed record ValidateDeploymentArtifactRequest(
    string ResourceType,
    string ResourceName,
    string ArtifactId,
    string RevisionId,
    string? EntryPath = null,
    string? ArtifactLayoutKind = null);

public sealed record LogSourceResponse(
    string Id,
    string Name,
    string Provider,
    string SourceName,
    LogSourceKind SourceKind,
    ResourceLogSourceKind Kind,
    LogFormat Format,
    LogStorageResponse Storage,
    LogSourceCapabilities Capabilities,
    string? ResourceId,
    string? ArtifactId,
    string? Location,
    string? ProducerResourceId,
    string? Description,
    ResourceLogSourceOrigin Origin,
    LogSourceConfigurationResponse Configuration,
    ResourceLogSourcePurpose Purpose,
    LogSourceAvailability Availability,
    bool SupportsStreaming);

public sealed record ResourceEventResponse(
    string ResourceId,
    string EventType,
    string Message,
    DateTimeOffset Timestamp,
    string? TriggeredBy,
    string Severity,
    string? TraceId,
    string? SpanId);

public sealed record CloudShellNotificationResponse(
    string Id,
    string RecipientKey,
    string Title,
    string Message,
    string Severity,
    CloudShellNotificationStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? Source,
    string? ResourceId,
    string? EventType,
    string? EventId,
    string? CorrelationId,
    string? TemplateKey,
    DateTimeOffset? ReadAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? DismissedAt,
    IReadOnlyList<CloudShellNotificationActionResponse>? Actions,
    IReadOnlyDictionary<string, string>? Attributes);

public sealed record CreateCloudShellNotificationRequest(
    string RecipientKey,
    string Title,
    string Message,
    string Severity,
    CloudShellNotificationStatus Status,
    string? Source = null,
    string? ResourceId = null,
    string? EventType = null,
    string? EventId = null,
    string? CorrelationId = null,
    string? TemplateKey = null,
    IReadOnlyList<CloudShellNotificationActionRequest>? Actions = null,
    IReadOnlyDictionary<string, string>? Attributes = null);

public sealed record CloudShellNotificationActionResponse(
    string Id,
    string Label,
    CloudShellNotificationTargetResponse? Target,
    bool IsPrimary);

public sealed record CloudShellNotificationTargetResponse(
    string Href,
    string? Label = null);

public sealed record CloudShellNotificationActionRequest(
    string Id,
    string Label,
    CloudShellNotificationTargetRequest? Target = null,
    bool IsPrimary = false);

public sealed record CloudShellNotificationTargetRequest(
    string Href,
    string? Label = null);

public sealed record ResourceDeploymentRecordResponse(
    string DeploymentId,
    string OrchestratorId,
    string SourceResourceId,
    string ServiceId,
    string RuntimeRevisionId,
    ResourceOrchestratorDeploymentStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    string? TriggeredBy,
    string? Cause,
    string? Message,
    string? Error,
    string? EnvironmentRevisionId,
    int? EnvironmentRevisionNumber,
    DateTimeOffset? EnvironmentRevisionCreatedAt,
    ResourceOrchestratorRevisionStatus? EnvironmentRevisionStatus,
    string? BasedOnEnvironmentRevisionId,
    string? ProvisionedBy,
    ResourceOrchestratorReplicaGroup? ReplicaGroup,
    ResourceOrchestratorDeploymentDefinition? Definition);

public sealed record ResourceReplicaSlotStateResponse(
    string ResourceId,
    int SlotOrdinal,
    string? ServiceId,
    string? ReplicaGroupId,
    string? RuntimeRevisionId,
    ResourceReplicaSlotReconciliationStatus Status,
    string? Detail,
    DateTimeOffset ObservedAt,
    DateTimeOffset? LastAttemptedAt,
    DateTimeOffset? LastCompletedAt,
    int AttemptCount,
    string? TriggeredBy,
    string? LastResult);

public sealed record LogEntryResponse(
    DateTimeOffset Timestamp,
    string Message,
    string? Severity,
    string? Source,
    string? EventId,
    string? Category,
    string? TraceId,
    string? SpanId,
    string? ExceptionSummary,
    IReadOnlyDictionary<string, string>? Attributes);

public sealed record LogSessionEntryResponse(
    string SourceId,
    LogEntryResponse Entry);

public sealed record CloudShellUserSettingResponse(
    string Key,
    string Value,
    DateTimeOffset UpdatedAt);

public sealed record SetCloudShellUserSettingRequest(string Value);

internal static class CloudShellControlPlaneDtoMapper
{
    public static ResourceResponse ToResponse(
        this Resource resource,
        ResourceGroup? group,
        bool isRegistered) =>
        new(
            resource.Id,
            resource.Name,
            resource.DisplayName,
            resource.Kind,
            resource.EffectiveTypeId,
            resource.ResourceClass,
            resource.Provider,
            resource.Region,
            resource.State,
            resource.Endpoints.Select(ToResponse).ToArray(),
            resource.PrimaryEndpoint,
            resource.Version,
            resource.LastUpdated,
            resource.DependsOn,
            resource.DetailRoute,
            resource.ParentResourceId,
            group?.ToResponse(),
            isRegistered,
            resource.ResourceAttributes,
            resource.ResourceLogSources.Select(ToResponse).ToArray(),
            resource.ResourceCapabilities.Select(ToResponse).ToArray(),
            resource.ResourceEndpointMappings.Select(ToResponse).ToArray(),
            resource.ResourceEndpointNetworkMappings.Select(ToResponse).ToArray(),
            resource.ResourceLoadBalancerEntrypoints.Select(ToResponse).ToArray(),
            resource.ResourceLoadBalancerRoutes.Select(ToResponse).ToArray(),
            resource.IdentityBinding?.ToResponse(),
            CreateResourceActionDictionary(resource),
            resource.Source,
            resource.ManagementMode,
            resource.Visibility,
            resource.OwnerResourceId,
            resource.CleanupBehavior,
            resource.Observability?.ToResponse(), resource.ResourceTags, resource.ResourceSystemLabels);

    public static ResourceObservabilityResponse ToResponse(
        this ResourceObservability observability) =>
        new(
            observability.Logs,
            observability.Traces,
            observability.Metrics,
            observability.OtlpEndpoint,
            observability.OtlpProtocol,
            observability.OtlpHeaders,
            observability.ServiceName,
            observability.Attributes,
            (observability.Scopes ?? [])
                .Select(scope => scope.ToResponse())
                .ToArray(),
            observability.TelemetrySources
                .Select(source => source.ToResponse())
                .ToArray());

    public static TelemetryScopeDescriptorResponse ToResponse(
        this TelemetryScopeDescriptor scope) =>
        new(
            scope.ScopeResourceId,
            scope.Name,
            scope.Kind,
            scope.Description,
            scope.DeploymentRevision,
            scope.ScopeAttributes);

    public static TelemetrySourceDescriptorResponse ToResponse(
        this TelemetrySourceDescriptor source) =>
        new(
            source.Id,
            source.Name,
            source.Signals,
            source.Kind,
            source.Endpoint,
            source.Protocol,
            source.Description,
            source.SourceScopes
                .Select(scope => scope.ToResponse())
                .ToArray(),
            source.SourceAttributes);

    public static ResourceEndpointResponse ToResponse(this ResourceEndpoint endpoint) =>
        new(
            endpoint.Name,
            endpoint.Protocol,
            endpoint.IsExternal,
            endpoint.Exposure,
            endpoint.TargetPort);

    public static ResourceCapabilityResponse ToResponse(this ResourceCapability capability) =>
        new(capability.Id, capability.Metadata);

    public static ResourceLogSourceResponse ToResponse(this ResourceLogSource source) =>
        new(
            source.Id,
            source.Name,
            source.Kind,
            source.Format,
            source.Storage.ToResponse(),
            source.Capabilities,
            source.Location,
            source.ProducerResourceId,
            source.Description,
            source.Origin,
            source.Configuration.ToResponse(),
            source.Purpose,
            source.Availability);

    public static LogStorageResponse ToResponse(this LogStorage storage) =>
        new(storage.Kind);

    public static LogSourceConfigurationResponse ToResponse(this LogSourceConfiguration configuration) =>
        new(configuration.IsConfigurable, configuration.SchemaId);

    public static ResourceEndpointReferenceResponse ToResponse(this ResourceEndpointReference reference) =>
        new(reference.ResourceId, reference.EndpointName);

    public static ResourceEndpointMappingResponse ToResponse(this ResourceEndpointMappingDefinition mapping) =>
        new(
            mapping.Id,
            mapping.Name,
            mapping.Source.ToResponse(),
            mapping.Target.ToResponse(),
            mapping.NetworkResourceId,
            mapping.ProviderResourceId);

    public static ResourceEndpointNetworkMappingResponse ToResponse(this ResourceEndpointNetworkMapping mapping) =>
        new(
            mapping.Id,
            mapping.Name,
            mapping.Target.ToResponse(),
            mapping.Address,
            mapping.Exposure,
            mapping.NetworkResourceId,
            mapping.ProviderResourceId,
            mapping.SourceEndpointName);

    public static LoadBalancerRouteResponse ToResponse(this LoadBalancerRoute route) =>
        new(
            route.Id,
            route.Name,
            route.Kind,
            route.EntrypointName,
            route.Match.ToResponse(),
            route.Target.ToResponse());

    public static LoadBalancerEntrypointResponse ToResponse(this LoadBalancerEntrypoint entrypoint) =>
        new(
            entrypoint.Name,
            entrypoint.Protocol,
            entrypoint.Port,
            entrypoint.Exposure,
            entrypoint.Certificate?.ToResponse());

    public static CertificateReferenceResponse ToResponse(this CertificateReference certificate) =>
        new(
            certificate.VaultResourceId,
            certificate.CertificateName,
            certificate.Version);

    public static LoadBalancerRouteMatchResponse ToResponse(this LoadBalancerRouteMatch match) =>
        new(match.Host, match.PathPrefix, match.Port);

    public static LoadBalancerRouteTargetResponse ToResponse(this LoadBalancerRouteTarget target) =>
        new(target.ResourceId, target.EndpointName, target.Port);

    public static ResourceActionResponse ToResponse(
        this ResourceAction action,
        string resourceId)
    {
        var presentation = action.EffectivePresentation;
        return new(
            action.Id,
            action.DisplayName,
            action.Kind,
            action.Description,
            ResourceActionPermissions.GetRequiredPermission(action),
            presentation.DisplayStyle,
            presentation.Icon,
            action.RequiresConfirmation,
            "POST",
            $"{CloudShellControlPlaneApiDefaults.RoutePrefix}/resources/{Uri.EscapeDataString(resourceId)}/actions/{Uri.EscapeDataString(action.Id)}");
    }

    public static ResourceIdentityBindingResponse ToResponse(
        this ResourceIdentityBinding identity) =>
        new(
            identity.Kind,
            identity.Name,
            identity.ProviderId,
            identity.Subject,
            identity.IdentityScopes,
            identity.IdentityClaims);

    public static ResourceIdentityBinding ToResourceIdentityBinding(
        this ResourceIdentityBindingResponse response) =>
        new(
            response.ProviderId,
            response.Subject,
            response.Scopes,
            response.Claims,
            response.Kind,
            response.Name);

    public static ResourceIdentityReferenceResponse ToResponse(
        this ResourceIdentityReference identity) =>
        new(identity.ResourceId, identity.Name);

    public static ResourcePrincipalReferenceResponse ToResponse(
        this ResourcePrincipalReference principal) =>
        new(
            principal.Kind,
            principal.Id,
            principal.DisplayName,
            principal.ProviderId,
            principal.SourceResourceId,
            principal.SourceIdentityName);

    public static ResourcePrincipalReference ToDomain(
        this ResourcePrincipalReferenceResponse principal) =>
        new(
            principal.Kind,
            principal.Id,
            principal.DisplayName,
            principal.ProviderId,
            principal.SourceResourceId,
            principal.SourceIdentityName);

    public static ResourcePrincipalResponse ToResponse(
        this ResourcePrincipal principal) =>
        new(
            principal.Reference.ToResponse(),
            principal.DisplayName,
            principal.Description,
            principal.PrincipalAttributes);

    public static ResourcePermissionGrantResponse ToResponse(
        this ResourcePermissionGrant grant) =>
        new(
            grant.Principal.ToResponse(),
            grant.TargetResourceId,
            grant.Permission);

    public static ResourcePermissionEvaluationResponse ToResponse(
        this ResourcePermissionEvaluation evaluation) =>
        new(
            evaluation.Identity.ToResponse(),
            evaluation.Principal.ToResponse(),
            evaluation.TargetResourceId,
            evaluation.Permission,
            evaluation.IsAllowed,
            evaluation.Grant?.ToResponse());

    public static ResourcePermissionGrantStatusResponse ToResponse(
        this ResourcePermissionGrantStatus status) =>
        new(
            status.Grant.ToResponse(),
            status.State,
            status.Detail,
            status.ProviderId,
            status.ObservedAt);

    public static ResourceIdentityProvisioningResponse ToResponse(
        this ResourceIdentityProvisioningResult result) =>
        new(
            result.ProviderId,
            result.ProvisioningDiagnostics
                .Select(diagnostic => diagnostic.ToResponse())
                .ToArray());

    public static ResourceIdentityProviderSetupResponse ToResponse(
        this ResourceIdentityProviderSetupResult result) =>
        new(
            result.ProviderId,
            result.SetupDiagnostics
                .Select(diagnostic => diagnostic.ToResponse())
                .ToArray());

    public static ResourceIdentityProvisioningStatusResultResponse ToResponse(
        this ResourceIdentityProvisioningStatusResult result) =>
        new(
            result.ProviderId,
            result.Statuses
                .Select(status => status.ToResponse())
                .ToArray(),
            result.ProvisioningDiagnostics
                .Select(diagnostic => diagnostic.ToResponse())
                .ToArray());

    public static ResourceIdentityProvisioningStatusResponse ToResponse(
        this ResourceIdentityProvisioningStatus status) =>
        new(
            status.Identity.ToResponse(),
            status.State,
            status.Detail,
            status.ObservedAt);

    public static ResourceIdentityProvisioningDiagnosticResponse ToResponse(
        this ResourceIdentityProvisioningDiagnostic diagnostic) =>
        new(
            diagnostic.Severity,
            diagnostic.Message,
            diagnostic.Identity?.ToResponse(),
            diagnostic.ProviderId);

    public static ResourceIdentityReference ToResourceIdentityReference(
        this ResourceIdentityReferenceResponse response) =>
        new(response.ResourceId, response.Name);

    private static IReadOnlyDictionary<string, ResourceActionResponse> CreateResourceActionDictionary(
        Resource resource) =>
        resource.ResourceActions
            .GroupBy(action => action.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Last().ToResponse(resource.Id),
                StringComparer.OrdinalIgnoreCase);

    public static ResourceGroupResponse ToResponse(this ResourceGroup group) =>
        new(group.Id, group.Name, group.Description, group.ResourceIds);

    public static ResourceRegistrationResponse ToResponse(this ResourceRegistration registration) =>
        new(
            registration.ResourceId,
            registration.ProviderId,
            registration.ResourceGroupId,
            registration.RegisteredAt,
            registration.DependsOn,
            registration.IdentityBinding?.ToResponse(), registration.Tags);

    public static ResourceOperationCapabilitiesResponse ToResponse(
        this ResourceOperationCapabilities capabilities) =>
        new(
            capabilities.ResourceId,
            capabilities.CanManage,
            capabilities.CanDelete,
            capabilities.ExecutableActionIds,
            capabilities.ResourceActionCapabilities.Select(ToResponse).ToArray());

    public static ResourceActionCapabilityResponse ToResponse(
        this ResourceActionCapability capability) =>
        new(
            capability.ActionId,
            capability.CanExecute,
            capability.Reason);

    public static DeploymentArtifactStoreStatusResponse ToResponse(
        this DeploymentArtifactStoreStatus status) =>
        new(
            status.IsEnabled,
            status.Kind,
            status.MaxUploadBytes,
            status.AllowedPackageKinds);

    public static DeploymentArtifactLayoutResponse ToResponse(
        this DeploymentArtifactLayoutDescriptor layout) =>
        new(
            layout.ResourceTypeId.ToString(),
            layout.Kind,
            layout.DisplayName,
            layout.Description,
            layout.PackageKinds,
            layout.DefaultPackageKind,
            layout.DefaultEntryPath,
            layout.EntryPathRequired,
            layout.IsDefault,
            layout.LayoutMetadata);

    public static DeploymentArtifactUploadSessionResponse ToResponse(
        this DeploymentArtifactUploadSession session) =>
        new(
            session.UploadId,
            session.ExpiresAt,
            session.MaxUploadBytes,
            session.AllowedPackageKinds);

    public static DeploymentArtifactRevisionResponse ToResponse(
        this DeploymentArtifactRevision revision) =>
        new(
            revision.ArtifactId,
            revision.RevisionId,
            revision.PackageKind,
            revision.ContentSha256,
            revision.SizeBytes,
            revision.CreatedAt,
            revision.ArtifactLayoutKind,
            revision.SourceKind,
            revision.SourceVersion,
            revision.CanRehydrate);

    public static LogSourceResponse ToResponse(this LogSource source) =>
        new(
            source.Id,
            source.Name,
            source.Provider,
            source.SourceName,
            source.SourceKind,
            source.Kind,
            source.Format,
            source.Storage.ToResponse(),
            source.Capabilities,
            source.ResourceId,
            source.ArtifactId,
            source.Location,
            source.ProducerResourceId,
            source.Description,
            source.Origin,
            source.Configuration.ToResponse(),
            source.Purpose,
            source.Availability,
            source.SupportsStreaming);

    public static ResourceEventResponse ToResponse(this ResourceEvent resourceEvent) =>
        new(
            resourceEvent.ResourceId,
            resourceEvent.EventType,
            resourceEvent.Message,
            resourceEvent.Timestamp,
            resourceEvent.TriggeredBy,
            ResourceSignalSeverityParser.ToLevel(resourceEvent.Severity),
            resourceEvent.TraceId,
            resourceEvent.SpanId);

    public static CloudShellNotificationResponse ToResponse(
        this CloudShellNotificationInstance notification) =>
        new(
            notification.Id,
            notification.RecipientKey,
            notification.Title,
            notification.Message,
            ResourceSignalSeverityParser.ToLevel(notification.Severity),
            notification.Status,
            notification.CreatedAt,
            notification.UpdatedAt,
            notification.Source,
            notification.ResourceId,
            notification.EventType,
            notification.EventId,
            notification.CorrelationId,
            notification.TemplateKey,
            notification.ReadAt,
            notification.AcknowledgedAt,
            notification.DismissedAt,
            notification.Actions?
                .Select(action => action.ToResponse())
                .ToArray(),
            notification.Attributes);

    public static CreateCloudShellNotificationCommand ToCommand(
        this CreateCloudShellNotificationRequest request) =>
        new(
            request.RecipientKey,
            request.Title,
            request.Message,
            ResourceSignalSeverityParser.FromName(request.Severity),
            request.Status,
            Source: request.Source,
            ResourceId: request.ResourceId,
            EventType: request.EventType,
            EventId: request.EventId,
            CorrelationId: request.CorrelationId,
            TemplateKey: request.TemplateKey,
            Actions: request.Actions?
                .Select(action => action.ToCommand())
                .ToArray(),
            Attributes: request.Attributes);

    public static CloudShellNotificationActionResponse ToResponse(
        this CloudShellNotificationAction action) =>
        new(
            action.Id,
            action.Label,
            action.Target?.ToResponse(),
            action.IsPrimary);

    public static CloudShellNotificationTargetResponse ToResponse(
        this CloudShellNotificationTarget target) =>
        new(target.Href, target.Label);

    public static CloudShellNotificationAction ToCommand(
        this CloudShellNotificationActionRequest action) =>
        new(
            action.Id,
            action.Label,
            action.Target?.ToCommand(),
            action.IsPrimary);

    public static CloudShellNotificationTarget ToCommand(
        this CloudShellNotificationTargetRequest target) =>
        new(target.Href, target.Label);

    public static ResourceDeploymentRecordResponse ToResponse(this ResourceDeploymentRecord deployment) =>
        new(
            deployment.DeploymentId,
            deployment.OrchestratorId,
            deployment.SourceResourceId,
            deployment.ServiceId,
            deployment.RuntimeRevisionId,
            deployment.Status,
            deployment.StartedAt,
            deployment.CompletedAt,
            deployment.TriggeredBy,
            deployment.Cause,
            deployment.Message,
            deployment.Error,
            deployment.EnvironmentRevisionId,
            deployment.EnvironmentRevisionNumber,
            deployment.EnvironmentRevisionCreatedAt,
            deployment.EnvironmentRevisionStatus,
            deployment.BasedOnEnvironmentRevisionId,
            deployment.ProvisionedBy,
            deployment.ReplicaGroup,
            deployment.Definition);

    public static ResourceReplicaSlotStateResponse ToResponse(this ResourceReplicaSlotState state) =>
        new(
            state.ResourceId,
            state.SlotOrdinal,
            state.ServiceId,
            state.ReplicaGroupId,
            state.RuntimeRevisionId,
            state.Status,
            state.Detail,
            state.ObservedAt,
            state.LastAttemptedAt,
            state.LastCompletedAt,
            state.AttemptCount,
            state.TriggeredBy,
            state.LastResult);

    public static LogEntryResponse ToResponse(this LogEntry entry) =>
        new(
            entry.Timestamp,
            entry.Message,
            entry.Severity,
            entry.Source,
            entry.EventId,
            entry.Category,
            entry.TraceId,
            entry.SpanId,
            entry.ExceptionSummary,
            entry.Attributes);

    public static LogSessionEntryResponse ToResponse(this LogSessionEntry entry) =>
        new(entry.SourceId, entry.Entry.ToResponse());

    public static CloudShellUserSettingResponse ToResponse(this CloudShellUserSetting setting) =>
        new(setting.Key, setting.Value, setting.UpdatedAt);
}

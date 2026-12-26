using CloudShell.Abstractions.Authorization;
using CloudShell.Client.Authentication;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.Notifications;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Usage;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ResourceDefinitionTemplate = CloudShell.ResourceModel.ResourceTemplate;
using ResourceDefinitionValidationResult = CloudShell.ResourceModel.ResourceDefinitionValidationResult;

namespace CloudShell.ControlPlane.Client;

public sealed class RemoteControlPlane : IControlPlane
{
    private const string RoutePrefix = "api/control-plane/v1";
    private const string ContainerAppsRoutePrefix = "api/container-apps/v1";
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient httpClient;

    private readonly CancellationToken connectionEnded, sessionEnded, principalChanged;

    internal RemoteControlPlane(HttpClient httpClient, CancellationToken connectionEnded,
        CancellationToken sessionEnded, CancellationToken principalChanged) : this(httpClient)
    {
        this.connectionEnded = connectionEnded;
        this.sessionEnded = sessionEnded;
        this.principalChanged = principalChanged;
    }

    public RemoteControlPlane(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        this.httpClient = httpClient;
    }

    public RemoteControlPlane(
        Uri baseAddress,
        CloudShellResourceCredential credential,
        IEnumerable<string>? scopes = null)
        : this(CreateAuthenticatedHttpClient(baseAddress, credential, scopes))
    {
    }

    public event EventHandler<ResourceChangeNotification>? ResourcesChanged;

    public async Task<IReadOnlyList<ResourceGroup>> ListResourceGroupsAsync(
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceGroupResponse>>(
            "resource-groups",
            cancellationToken))
        .Select(response => response.ToResourceGroup())
        .ToArray();

    public async Task<ResourceGroup?> GetResourceGroupForResourceAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.GetAsync(
            BuildUri($"resources/{Escape(resourceId)}/resource-group"),
            cancellationToken);
        if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<ResourceGroupResponse>(response, cancellationToken))
            .ToResourceGroup();
    }

    public async Task<ResourceGroup> CreateResourceGroupAsync(
        CreateResourceGroupCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resource-groups"),
            new CreateResourceGroupRequest(command.Name, command.Description),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<ResourceGroupResponse>(response, cancellationToken))
            .ToResourceGroup();
    }

    public async Task<IReadOnlyList<Resource>> ListAvailableResourcesAsync(
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceResponse>>(
            "resources/available",
            cancellationToken))
        .Select(response => response.ToResource())
        .ToArray();

    public async Task<IReadOnlyList<Resource>> ListResourcesAsync(
        ResourceQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceResponse>>(
            "resources",
            cancellationToken,
            ("resourceGroupId", query?.ResourceGroupId),
            ("parentResourceId", query?.ParentResourceId),
            ("resourceType", query?.ResourceType),
            ("isRegistered", query?.IsRegistered?.ToString()),
            ("resourceClass", query?.ResourceClass?.ToString()),
            ("state", query?.State?.ToString()), ("provider", query?.Provider), ("filter", query?.Filter)))
        .Select(response => response.ToResource())
        .ToArray();

    public async Task<Resource?> GetResourceAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await GetOptionalAsync<ResourceResponse>(
            $"resources/{Escape(resourceId)}",
            cancellationToken);
        return response?.ToResource();
    }

    public Task<ResourceEffectiveAccess?> GetEffectiveAccessAsync(
        string resourceId, CancellationToken cancellationToken = default) =>
        GetOptionalAsync<ResourceEffectiveAccess>($"resources/{Escape(resourceId)}/effective-access", cancellationToken);

    public Task<OperatorAccessChange?> SetOperatorAccessAsync(
        string resourceId, string identifier, bool grant, CancellationToken cancellationToken = default) =>
        ChangeOperatorAccessAsync($"resources/{Escape(resourceId)}", identifier, grant, cancellationToken);

    public Task<OperatorAccessChange?> SetGroupOperatorAccessAsync(
        string groupId, string identifier, bool grant, CancellationToken cancellationToken = default) =>
        ChangeOperatorAccessAsync($"resource-groups/{Escape(groupId)}", identifier, grant, cancellationToken);

    public Task<AdministrationUsage?> GetAdministrationUsageAsync(CancellationToken cancellationToken = default) =>
        GetOptionalAsync<AdministrationUsage>("administration/usage", cancellationToken);

    public Task<MembershipDirectory?> GetMembershipDirectoryAsync(CancellationToken cancellationToken = default) =>
        GetOptionalAsync<MembershipDirectory>("administration/members", cancellationToken);

    public Task<ControlPlaneAdministration?> GetAdministrationAsync(CancellationToken cancellationToken = default) =>
        GetOptionalAsync<ControlPlaneAdministration>("administration", cancellationToken);

    public Task<LifecycleEventReview?> ReviewLifecycleEventsAsync(CancellationToken cancellationToken = default) =>
        GetOptionalAsync<LifecycleEventReview>("lifecycle-events", cancellationToken);

    public async Task<bool?> RetryLifecycleEventAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(BuildUri("lifecycle-events/retry"), eventId,
            SerializerOptions, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<bool>(response, cancellationToken);
    }

    public Task<OperatorAssignmentReview?> ReviewOperatorAssignmentsAsync(CancellationToken cancellationToken = default) =>
        GetOptionalAsync<OperatorAssignmentReview>("operator-assignments/review", cancellationToken);

    public async Task<OperatorAccessChange?> RevokeOperatorAssignmentAsync(Guid assignmentId, OperatorAssignmentIssue issue,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildUri($"operator-assignments/{assignmentId:D}/revoke"), issue, SerializerOptions, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<OperatorAccessChange>(response, cancellationToken);
    }

    private async Task<OperatorAccessChange?> ChangeOperatorAccessAsync(
        string target, string identifier, bool grant, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildUri($"{target}/effective-access/operator"), new { identifier, grant },
            SerializerOptions, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, cancellationToken);
        var result = await ReadRequiredAsync<OperatorAccessChange>(response, cancellationToken);
        return result.Granted == grant ? result : null;
    }

    public async Task<ResourceEffectiveAccess?> InspectResourceAccessAsync(
        string resourceId, string identifier, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            BuildUri($"resources/{Escape(resourceId)}/effective-access/inspect"), new { identifier },
            SerializerOptions, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, cancellationToken);
        var report = await ReadRequiredAsync<ResourceEffectiveAccess>(response, cancellationToken);
        return report.IsDirectorySnapshot && string.Equals(report.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase)
            ? report : null;
    }

    public async Task<IReadOnlyList<Resource>> ListResourceChildrenAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceResponse>>(
            $"resources/{Escape(resourceId)}/children",
            cancellationToken))
        .Select(response => response.ToResource())
        .ToArray();

    public async Task<IReadOnlyList<ResourceRegistration>> ListResourceRegistrationsAsync(
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceRegistrationResponse>>(
            "registrations",
            cancellationToken))
        .Select(response => response.ToResourceRegistration())
        .ToArray();

    public async Task<ResourceRegistration?> GetResourceRegistrationAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await GetOptionalAsync<ResourceRegistrationResponse>(
            $"registrations/{Escape(resourceId)}",
            cancellationToken);
        return response?.ToResourceRegistration();
    }

    public async Task CreateResourceAsync(
        CreateResourceCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resources"),
            new CreateResourceRequest(
                command.ProviderId,
                command.ResourceType,
                command.ResourceId,
                command.Name,
                command.Configuration,
                command.ResourceGroupId,
                command.ResourceClass,
                command.Attributes,
                command.StartAfterCreate, command.Tags),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceCreated,
            command.ResourceId,
            AffectedResourceIds: [command.ResourceId]));
    }

    public async Task<IReadOnlyDictionary<string, ResourceOperationCapabilities>> GetResourceOperationCapabilitiesAsync(
        IReadOnlyList<string> resourceIds,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resources/capabilities"),
            new ResourceOperationCapabilitiesRequest(resourceIds),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return (await ReadRequiredAsync<IReadOnlyList<ResourceOperationCapabilitiesResponse>>(
                response,
                cancellationToken))
            .Select(item => item.ToCapabilities())
            .ToDictionary(
                item => item.ResourceId,
                StringComparer.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<ResourcePermissionGrant>> ListResourcePermissionGrantsAsync(
        ResourcePermissionGrantQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourcePermissionGrantResponse>>(
            "resource-permission-grants",
            cancellationToken,
            ("principalKind", query?.Principal is { } principal
                ? ((int)principal.Kind).ToString(CultureInfo.InvariantCulture)
                : null),
            ("principalId", query?.Principal?.Id),
            ("principalProviderId", query?.Principal?.ProviderId),
            ("targetResourceId", query?.TargetResourceId),
            ("permission", query?.Permission)))
        .Select(response => response.ToResourcePermissionGrant())
        .ToArray();

    public async Task<IReadOnlyList<ResourcePermissionGrantStatus>> ListResourcePermissionGrantStatusesAsync(
        ResourcePermissionGrantQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourcePermissionGrantStatusResponse>>(
            "resource-permission-grants/status",
            cancellationToken,
            ("principalKind", query?.Principal is { } principal
                ? ((int)principal.Kind).ToString(CultureInfo.InvariantCulture)
                : null),
            ("principalId", query?.Principal?.Id),
            ("principalProviderId", query?.Principal?.ProviderId),
            ("targetResourceId", query?.TargetResourceId),
            ("permission", query?.Permission)))
        .Select(response => response.ToResourcePermissionGrantStatus())
        .ToArray();

    public async Task<IReadOnlyList<ResourcePrincipal>> QueryResourcePrincipalsAsync(
        ResourcePrincipalQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourcePrincipalResponse>>(
            "resource-principals",
            cancellationToken,
            ("searchText", query?.SearchText),
            ("kinds", FormatPrincipalKinds(query?.PrincipalKinds)),
            ("providerId", query?.ProviderId),
            ("limit", query?.Limit?.ToString())))
        .Select(response => response.ToResourcePrincipal())
        .ToArray();

    public async Task<ResourcePermissionEvaluation> EvaluateResourcePermissionGrantAsync(
        ResourceIdentityReference identity,
        string targetResourceId,
        string permission,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resource-permission-grants/evaluate"),
            new ResourcePermissionEvaluationRequest(
                identity.ToResponse(),
                targetResourceId,
                permission),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<ResourcePermissionEvaluationResponse>(response, cancellationToken))
            .ToResourcePermissionEvaluation();
    }

    public async Task GrantResourcePermissionAsync(
        GrantResourcePermissionCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resource-permission-grants"),
            new GrantResourcePermissionRequest(
                command.Principal.ToResponse(),
                command.TargetResourceId,
                command.Permission),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourcePermissionGrantsChanged,
            command.Principal.SourceResourceId,
            AffectedResourceIds: GetGrantAffectedResourceIds(command.Principal, command.TargetResourceId)));
    }

    public async Task RevokeResourcePermissionAsync(
        RevokeResourcePermissionCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resource-permission-grants/revoke"),
            new RevokeResourcePermissionRequest(
                command.Principal.ToResponse(),
                command.TargetResourceId,
                command.Permission),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourcePermissionGrantsChanged,
            command.Principal.SourceResourceId,
            AffectedResourceIds: GetGrantAffectedResourceIds(command.Principal, command.TargetResourceId)));
    }

    public async Task<ResourceIdentityProvisioningResult> ProvisionResourceIdentityAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri($"resources/{Escape(resourceId)}/identity/provision"),
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<ResourceIdentityProvisioningResponse>(response, cancellationToken))
            .ToResourceIdentityProvisioningResult();
    }

    public async Task<ResourceIdentityProvisioningStatusResult> GetResourceIdentityProvisioningStatusAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.GetAsync(
            BuildUri($"resources/{Escape(resourceId)}/identity/provisioning-status"),
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<ResourceIdentityProvisioningStatusResultResponse>(response, cancellationToken))
            .ToResourceIdentityProvisioningStatusResult();
    }

    public async Task<ResourceIdentityProviderSetupResult> SetupResourceIdentityProviderAsync(
        string providerId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri($"identity-providers/{Escape(providerId)}/setup"),
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<ResourceIdentityProviderSetupResponse>(response, cancellationToken))
            .ToResourceIdentityProviderSetupResult();
    }

    public async Task RegisterResourceAsync(
        RegisterResourceCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("registrations"),
            new RegisterResourceRequest(
                command.ProviderId,
                command.ResourceId,
                command.ResourceGroupId,
                command.DependsOn),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceRegistered,
            command.ResourceId,
            AffectedResourceIds: [command.ResourceId]));
    }

    public async Task RemoveResourceRegistrationAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.DeleteAsync(
            BuildUri($"registrations/{Escape(resourceId)}"),
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceRegistrationRemoved,
            resourceId,
            AffectedResourceIds: [resourceId]));
    }

    public async Task AssignResourceGroupAsync(
        AssignResourceGroupCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PutAsJsonAsync(
            BuildUri($"registrations/{Escape(command.ResourceId)}/group"),
            new AssignResourceGroupRequest(command.ResourceGroupId, command.DependsOn),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceGroupAssigned,
            command.ResourceId,
            AffectedResourceIds: [command.ResourceId]));
    }

    public async Task SetResourceDependenciesAsync(
        SetResourceDependenciesCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PutAsJsonAsync(
            BuildUri($"registrations/{Escape(command.ResourceId)}/dependencies"),
            new SetResourceDependenciesRequest(command.DependsOn),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceDependenciesChanged,
            command.ResourceId,
            AffectedResourceIds: [command.ResourceId]));
    }

    public async Task SetResourceTagsAsync(SetResourceTagsCommand command, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PutAsJsonAsync(BuildUri($"registrations/{Escape(command.ResourceId)}/tags"),
            new { Tags = ResourceTags.Validate(command.Tags) }, SerializerOptions, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(ResourceChangeKind.ResourceTagsChanged,
            command.ResourceId, AffectedResourceIds: [command.ResourceId]));
    }

    public async Task SetResourceIdentityAsync(
        SetResourceIdentityCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PutAsJsonAsync(
            BuildUri($"registrations/{Escape(command.ResourceId)}/identity"),
            new SetResourceIdentityRequest(command.Identity?.ToResponse()),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceIdentityChanged,
            command.ResourceId,
            AffectedResourceIds: [command.ResourceId]));
    }

    public async Task<ResourceProcedureResult> DeleteResourceAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.DeleteAsync(
            BuildUri($"resources/{Escape(resourceId)}"),
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = (await ReadRequiredAsync<ResourceProcedureResponse>(response, cancellationToken))
            .ToProcedureResult();
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceDeleted,
            resourceId,
            AffectedResourceIds: [resourceId]));
        return result;
    }

    public async Task<ResourceProcedureResult> ExecuteResourceActionAsync(
        ExecuteResourceActionCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri(
                $"resources/{Escape(command.ResourceId)}/actions/{Escape(command.ActionId)}",
                ("startDependencies", command.StartDependencies.ToString()),
                ("ignoreDependentWarning", command.IgnoreDependentWarning.ToString()),
                ("dependencyStartFailureBehavior", command.DependencyStartFailureBehavior?.ToString()),
                ("triggeredBy", command.TriggeredBy),
                ("cause", command.Cause),
                ("actingIdentityResourceId", command.ActingIdentity?.ResourceId),
                ("actingIdentityName", command.ActingIdentity?.Name)),
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = (await ReadRequiredAsync<ResourceProcedureResponse>(response, cancellationToken))
            .ToProcedureResult();
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceActionExecuted,
            command.ResourceId,
            command.ActionId,
            [command.ResourceId]));
        return result;
    }

    public async Task<ResourceProcedureResult> UpdateResourceImageAsync(
        UpdateResourceImageCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri(ContainerAppsRoutePrefix, $"{Escape(command.ResourceId)}/deployments"),
            new CreateContainerAppDeploymentRequest(
                command.Image,
                command.TriggeredBy,
                command.RequestedReplicas),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = (await ReadRequiredAsync<ResourceProcedureResponse>(response, cancellationToken))
            .ToProcedureResult();
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceImageUpdated,
            command.ResourceId,
            AffectedResourceIds: [command.ResourceId]));
        return result;
    }

    public async Task<ResourceProcedureResult> UpdateResourceReplicasAsync(
        UpdateResourceReplicasCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PutAsJsonAsync(
            BuildUri(ContainerAppsRoutePrefix, $"{Escape(command.ResourceId)}/replicas"),
            new UpdateResourceReplicasRequest(command.Replicas, command.RestartIfRunning, command.TriggeredBy),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var result = (await ReadRequiredAsync<ResourceProcedureResponse>(response, cancellationToken))
            .ToProcedureResult();
        NotifyResourcesChanged(new ResourceChangeNotification(
            ResourceChangeKind.ResourceReplicasUpdated,
            command.ResourceId,
            AffectedResourceIds: [command.ResourceId]));
        return result;
    }

    private void NotifyResourcesChanged(ResourceChangeNotification notification) =>
        ResourcesChanged?.Invoke(this, notification);

    private static IReadOnlyList<string> GetGrantAffectedResourceIds(
        ResourcePrincipalReference principal,
        string targetResourceId)
    {
        var affected = new List<string>();
        if (principal.Kind == ResourcePrincipalKind.ResourceIdentity &&
            !string.IsNullOrWhiteSpace(principal.SourceResourceId))
        {
            affected.Add(principal.SourceResourceId);
        }

        affected.Add(targetResourceId);
        return affected
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<ResourceTemplateExportResult> ExportResourceTemplateAsync(
        ResourceTemplateExportRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resource-templates/export"),
            request,
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<ResourceTemplateExportResult>(response, cancellationToken);
    }

    public async Task<ResourceDefinitionSchemaCatalogSnapshot> GetResourceDefinitionSchemaCatalogAsync(
        CancellationToken cancellationToken = default) =>
        await GetRequiredAsync<ResourceDefinitionSchemaCatalogSnapshot>(
            "resource-definition-schemas",
            cancellationToken);

    public async Task<ResourceTemplateApplyResult> ApplyResourceTemplateAsync(
        ResourceDefinitionTemplate template,
        CancellationToken cancellationToken = default) =>
        await ApplyResourceTemplateAsync(
            new ResourceTemplateApplyRequest(template),
            cancellationToken);

    public async Task<ResourceTemplatePreview> PreviewResourceTemplateAsync(
        ResourceTemplateApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resource-templates/preview"),
            request,
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<ResourceTemplatePreview>(response, cancellationToken);
    }

    public async Task<ResourceTemplateApplyResult> ApplyResourceTemplateAsync(
        ResourceTemplateApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("resource-templates/apply"),
            request,
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<ResourceTemplateApplyResult>(response, cancellationToken);
    }

    public async Task<DeploymentArtifactStoreStatus> GetDeploymentArtifactStoreStatusAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<DeploymentArtifactStoreStatusResponse>(
            BuildResourceArtifactPath(resourceId, "status"),
            cancellationToken))
        .ToDeploymentArtifactStoreStatus();

    public async Task<IReadOnlyList<DeploymentArtifactLayoutDescriptor>> ListDeploymentArtifactLayoutsAsync(
        string resourceId,
        DeploymentArtifactLayoutQuery query,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<DeploymentArtifactLayoutResponse>>(
            BuildResourceArtifactPath(resourceId, "layouts"),
            cancellationToken,
            ("resourceTypeId", query.ResourceTypeId.ToString()),
            ("providerId", query.ProviderId),
            ("environmentId", query.EnvironmentId),
            ("principalId", query.PrincipalId)))
        .Select(response => response.ToDeploymentArtifactLayoutDescriptor())
        .ToArray();

    public async Task<DeploymentArtifactUploadSession> CreateDeploymentArtifactUploadSessionAsync(
        CreateDeploymentArtifactUploadSessionCommand command,
        CancellationToken cancellationToken = default)
    {
        var resourceId = RequireValue(command.ResourceId, nameof(command.ResourceId));
        var response = await httpClient.PostAsJsonAsync(
            BuildUri(BuildResourceArtifactPath(resourceId, "upload")),
            new CreateDeploymentArtifactUploadSessionRequest(
                command.ResourceType,
                command.ResourceName,
                command.PackageKind,
                command.FileName,
                command.ContentLength,
                command.ContentSha256,
                command.ArtifactLayoutKind),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<DeploymentArtifactUploadSessionResponse>(response, cancellationToken))
            .ToDeploymentArtifactUploadSession();
    }

    public async Task UploadDeploymentArtifactContentAsync(
        string resourceId,
        string uploadId,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        using var requestContent = new StreamContent(content);
        requestContent.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        var response = await httpClient.PutAsync(
            BuildUri(BuildResourceArtifactPath(resourceId, $"uploads/{Escape(uploadId)}/content")),
            requestContent,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<DeploymentArtifactRevision> CompleteDeploymentArtifactUploadAsync(
        string resourceId,
        CompleteDeploymentArtifactUploadCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri(BuildResourceArtifactPath(resourceId, $"uploads/{Escape(command.UploadId)}/complete")),
            new CompleteDeploymentArtifactUploadRequest(command.ContentSha256),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<DeploymentArtifactRevisionResponse>(response, cancellationToken))
            .ToDeploymentArtifactRevision();
    }

    public async Task<DeploymentArtifactRevision?> GetDeploymentArtifactRevisionAsync(
        string resourceId,
        string artifactId,
        string revisionId,
        CancellationToken cancellationToken = default)
    {
        var response = await GetOptionalAsync<DeploymentArtifactRevisionResponse>(
            BuildResourceArtifactPath(resourceId, $"{Escape(artifactId)}/revisions/{Escape(revisionId)}"),
            cancellationToken);
        return response?.ToDeploymentArtifactRevision();
    }

    public async Task<IReadOnlyList<DeploymentArtifactRevision>> ListDeploymentArtifactRevisionsAsync(
        string resourceId,
        string artifactId,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<DeploymentArtifactRevisionResponse>>(
            BuildResourceArtifactPath(resourceId, $"{Escape(artifactId)}/revisions"),
            cancellationToken))
        .Select(response => response.ToDeploymentArtifactRevision())
        .ToArray();

    public async Task<ResourceDefinitionValidationResult> ValidateDeploymentArtifactAsync(
        string resourceId,
        ValidateDeploymentArtifactCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri(BuildResourceArtifactPath(resourceId, "validate")),
            new ValidateDeploymentArtifactRequest(
                command.ResourceType,
                command.ResourceName,
                command.ArtifactId,
                command.RevisionId,
                command.EntryPath,
                command.ArtifactLayoutKind),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<ResourceDefinitionValidationResult>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<LogSource>> ListLogSourcesAsync(
        LogQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<LogSourceResponse>>(
            "log-sources",
            cancellationToken,
            ("resourceId", query?.ResourceId),
            ("artifactId", query?.ArtifactId),
            ("sourceKind", query?.SourceKind?.ToString())))
        .Select(response => response.ToLogSource())
        .ToArray();

    public async Task<LogSource?> GetLogSourceAsync(
        string logSourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await GetOptionalAsync<LogSourceResponse>(
            $"log-sources/{Escape(logSourceId)}",
            cancellationToken);
        return response?.ToLogSource();
    }

    public async ValueTask<ILogSession?> OpenLogSessionAsync(
        LogSessionOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.SourceIds);
        var sourceIds = options.SourceIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (sourceIds.Length == 0)
        {
            return null;
        }

        var availableSourceIds = (await ListLogSourcesAsync(cancellationToken: cancellationToken))
            .Select(source => source.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return sourceIds.All(availableSourceIds.Contains)
            ? new RemoteLogSession(this, sourceIds)
            : null;
    }

    public async Task<IReadOnlyList<ResourceEvent>> ListResourceEventsAsync(
        ResourceEventQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceEventResponse>>(
            "resource-events",
            cancellationToken,
            ("resourceId", query?.ResourceId),
            ("eventType", query?.EventType),
            ("triggeredBy", query?.TriggeredBy),
            ("traceId", query?.TraceId),
            ("spanId", query?.SpanId),
            ("since", query?.Since?.ToString("O")),
            ("before", query?.Before?.ToString("O")),
            ("maxEvents", (query?.MaxEvents ?? 200).ToString())))
        .Select(response => response.ToResourceEvent())
        .ToArray();

    public event EventHandler<CloudShellNotificationsChangedEventArgs>? NotificationsChanged
    {
        add { }
        remove { }
    }

    public async Task<IReadOnlyList<CloudShellNotificationInstance>> ListNotificationsAsync(
        CloudShellNotificationQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<CloudShellNotificationResponse>>(
            "notifications",
            cancellationToken,
            ("recipientKey", query?.RecipientKey),
            ("includeDismissed", (query?.IncludeDismissed ?? false).ToString()),
            ("maxNotifications", (query?.MaxNotifications ?? 200).ToString(CultureInfo.InvariantCulture))))
        .Select(response => response.ToNotification())
        .ToArray();

    public async Task<CloudShellNotificationInstance> CreateNotificationAsync(
        CreateCloudShellNotificationCommand command,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("notifications"),
            new CreateCloudShellNotificationRequest(
                command.RecipientKey,
                command.Title,
                command.Message,
                ResourceSignalSeverityParser.ToLevel(command.Severity),
                command.Status,
                command.Source,
                command.ResourceId,
                command.EventType,
                command.EventId,
                command.CorrelationId,
                command.TemplateKey,
                command.Actions?
                    .Select(action => action.ToRequest())
                    .ToArray(),
                command.Attributes),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return (await ReadRequiredAsync<CloudShellNotificationResponse>(response, cancellationToken))
            .ToNotification();
    }

    public async Task AcknowledgeNotificationAsync(
        string notificationId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri($"notifications/{Escape(RequireValue(notificationId, nameof(notificationId)))}/acknowledge"),
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task HandleNotificationActionAsync(
        string notificationId,
        string actionId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri($"notifications/{Escape(RequireValue(notificationId, nameof(notificationId)))}/actions/{Escape(RequireValue(actionId, nameof(actionId)))}"),
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task DismissNotificationAsync(
        string notificationId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri($"notifications/{Escape(RequireValue(notificationId, nameof(notificationId)))}/dismiss"),
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<ResourceDeploymentRevision?> GetDeploymentRevisionAsync(
        string resourceId, CancellationToken cancellationToken = default) =>
        GetOptionalAsync<ResourceDeploymentRevision>($"resources/{Escape(resourceId)}/deployment-revision", cancellationToken);

    public async Task<IReadOnlyList<ResourceDeploymentRecord>> ListResourceDeploymentsAsync(
        ResourceDeploymentQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceDeploymentRecordResponse>>(
            "deployments",
            cancellationToken,
            ("sourceResourceId", query?.SourceResourceId),
            ("deploymentId", query?.DeploymentId),
            ("orchestratorId", query?.OrchestratorId),
            ("maxRecords", (query?.MaxRecords ?? 200).ToString(CultureInfo.InvariantCulture))))
        .Select(response => response.ToResourceDeploymentRecord())
        .ToArray();

    public async Task<IReadOnlyList<ResourceReplicaSlotState>> ListReplicaSlotStatesAsync(
        ResourceReplicaSlotStateQuery? query = null,
        CancellationToken cancellationToken = default) =>
        (await GetRequiredAsync<IReadOnlyList<ResourceReplicaSlotStateResponse>>(
            "replica-slot-states",
            cancellationToken,
            ("resourceId", query?.ResourceId),
            ("slotOrdinal", query?.SlotOrdinal?.ToString(CultureInfo.InvariantCulture)),
            ("replicaGroupId", query?.ReplicaGroupId),
            ("status", query?.Status?.ToString()),
            ("maxRecords", (query?.MaxRecords ?? 200).ToString(CultureInfo.InvariantCulture))))
        .Select(response => response.ToResourceReplicaSlotState())
        .ToArray();

    private async Task<IReadOnlyList<LogSessionEntry>> ReadLogSessionAsync(
        IReadOnlyList<string> sourceIds,
        int maxEntries,
        DateTimeOffset? before,
        CancellationToken cancellationToken)
    {
        var query = sourceIds
            .Select(sourceId => (Name: "sourceId", Value: (string?)sourceId))
            .Concat([
                ("maxEntries", maxEntries.ToString(CultureInfo.InvariantCulture)),
                ("before", before?.ToString("O"))
            ])
            .ToArray();
        return (await GetRequiredAsync<IReadOnlyList<LogSessionEntryResponse>>(
                "log-sessions/entries",
                cancellationToken,
                query))
            .Select(response => response.ToLogSessionEntry())
            .ToArray();
    }

    private async IAsyncEnumerable<LogSessionEntry> StreamLogSessionAsync(
        IReadOnlyList<string> sourceIds,
        int initialEntries,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var query = sourceIds
            .Select(sourceId => (Name: "sourceId", Value: (string?)sourceId))
            .Append(("initialEntries", initialEntries.ToString(CultureInfo.InvariantCulture)))
            .ToArray();
        using var response = await httpClient.GetAsync(
            BuildUri("log-sessions/stream", query),
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (line is null)
            {
                yield break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var entry = JsonSerializer.Deserialize<LogSessionEntryResponse>(line, SerializerOptions);
            if (entry is not null)
            {
                // No read is pending while the consumer processes a yielded entry.
                // Close the response on revocation even if it never asks for another.
                using var paused = cancellationToken.Register(static state => ((HttpResponseMessage)state!).Dispose(), response);
                cancellationToken.ThrowIfCancellationRequested();
                yield return entry.ToLogSessionEntry();
            }
        }
    }

    public Task<IReadOnlyList<TraceSpan>> ListTraceSpansAsync(
        TraceQuery? query = null,
        CancellationToken cancellationToken = default) =>
        GetRequiredAsync<IReadOnlyList<TraceSpan>>(
            "traces",
            cancellationToken,
            ("resourceId", query?.ResourceId),
            ("traceId", query?.TraceId),
            ("maxSpans", (query?.MaxSpans ?? 200).ToString()),
            ("scopeResourceId", query?.Scope?.ScopeResourceId),
            ("scopeName", query?.Scope?.ScopeName),
            ("scopeKind", query?.Scope?.ScopeKind),
            ("deploymentRevision", query?.Scope?.DeploymentRevision));

    public async Task IngestTraceSpansAsync(
        IEnumerable<TraceSpan> spans,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("traces/ingest"),
            new TraceIngestRequest(spans.ToArray()),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<IReadOnlyList<MetricPoint>> ListMetricPointsAsync(
        MetricQuery? query = null,
        CancellationToken cancellationToken = default) =>
        GetRequiredAsync<IReadOnlyList<MetricPoint>>(
            "metrics",
            cancellationToken,
            ("resourceId", query?.ResourceId),
            ("metricName", query?.MetricName),
            ("maxPoints", (query?.MaxPoints ?? 200).ToString()),
            ("scopeResourceId", query?.Scope?.ScopeResourceId),
            ("scopeName", query?.Scope?.ScopeName),
            ("scopeKind", query?.Scope?.ScopeKind),
            ("deploymentRevision", query?.Scope?.DeploymentRevision));

    public async Task IngestMetricPointsAsync(
        IEnumerable<MetricPoint> points,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("metrics/ingest"),
            new MetricIngestRequest(points.ToArray()),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<IReadOnlyList<UsageSample>> ListUsageSamplesAsync(
        UsageQuery? query = null,
        CancellationToken cancellationToken = default) =>
        GetRequiredAsync<IReadOnlyList<UsageSample>>(
            "usage",
            cancellationToken,
            ("resourceId", query?.ResourceId),
            ("usageName", query?.UsageName),
            ("maxSamples", (query?.MaxSamples ?? 200).ToString()),
            ("from", query?.From?.ToString("O", CultureInfo.InvariantCulture)),
            ("to", query?.To?.ToString("O", CultureInfo.InvariantCulture)));

    public Task<IReadOnlyList<UsageStatistic>> ListUsageStatisticsAsync(
        UsageStatisticsQuery? query = null,
        CancellationToken cancellationToken = default) =>
        GetRequiredAsync<IReadOnlyList<UsageStatistic>>(
            "usage/statistics",
            cancellationToken,
            ("resourceId", query?.ResourceId),
            ("usageName", query?.UsageName),
            ("from", query?.From?.ToString("O", CultureInfo.InvariantCulture)),
            ("to", query?.To?.ToString("O", CultureInfo.InvariantCulture)),
            ("maxStatistics", (query?.MaxStatistics ?? 200).ToString()));

    public async Task RecordUsageSamplesAsync(
        IEnumerable<UsageSample> samples,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsJsonAsync(
            BuildUri("usage/record"),
            new UsageRecordRequest(samples.ToArray()),
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<IReadOnlyDictionary<string, ResourceHealthSummary>> ListResourceHealthAsync(
        CancellationToken cancellationToken = default) =>
        GetRequiredAsync<IReadOnlyDictionary<string, ResourceHealthSummary>>(
            "resource-health",
            cancellationToken);

    public Task<ResourceHealthSummary?> GetResourceHealthAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        GetOptionalAsync<ResourceHealthSummary>(
            $"resources/{Escape(resourceId)}/health",
            cancellationToken);

    public Task<IReadOnlyList<ResourceHealthSummary>> ListResourceHealthSnapshotsAsync(
        string resourceId,
        int maxSnapshots = 100,
        CancellationToken cancellationToken = default) =>
        GetRequiredAsync<IReadOnlyList<ResourceHealthSummary>>(
            $"resources/{Escape(resourceId)}/health/snapshots",
            cancellationToken,
            ("maxSnapshots", Math.Clamp(maxSnapshots, 1, 10_000).ToString()));

    public async Task<IReadOnlyDictionary<string, ResourceHealthSummary>> RefreshResourceHealthAsync(
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri("resource-health/refresh"),
            null,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<IReadOnlyDictionary<string, ResourceHealthSummary>>(response, cancellationToken);
    }

    public async Task<ResourceHealthSummary?> RefreshResourceHealthAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri($"resources/{Escape(resourceId)}/health/refresh"),
            null,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<ResourceHealthSummary>(response, cancellationToken);
    }

    public Task<ResourceRecoveryPolicy?> GetResourceRecoveryPolicyAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        GetOptionalAsync<ResourceRecoveryPolicy>(
            $"resources/{Escape(resourceId)}/recovery-policy",
            cancellationToken);

    public async Task<ResourceRecoveryPolicy> SetResourceRecoveryPolicyAsync(
        string resourceId,
        ResourceRecoveryPolicy policy,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PutAsJsonAsync(
            BuildUri($"resources/{Escape(resourceId)}/recovery-policy"),
            policy,
            SerializerOptions,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<ResourceRecoveryPolicy>(response, cancellationToken);
    }

    public async Task ClearResourceRecoveryPolicyAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.DeleteAsync(
            BuildUri($"resources/{Escape(resourceId)}/recovery-policy"),
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public Task<ResourceRecoveryStatus?> GetResourceRecoveryStatusAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        GetOptionalAsync<ResourceRecoveryStatus>(
            $"resources/{Escape(resourceId)}/recovery-status",
            cancellationToken);

    public async Task<ResourceRecoveryStatus?> RefreshResourceRecoveryAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        var response = await httpClient.PostAsync(
            BuildUri($"resources/{Escape(resourceId)}/recovery-status/refresh"),
            null,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<ResourceRecoveryStatus>(response, cancellationToken);
    }

    public Task<bool> HasResourceMonitoringAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        GetRequiredAsync<bool>(
            $"resources/{Escape(resourceId)}/monitoring/availability",
            cancellationToken);

    public Task<ResourceMonitoringSnapshot?> GetResourceMonitoringAsync(
        string resourceId,
        CancellationToken cancellationToken = default) =>
        GetOptionalAsync<ResourceMonitoringSnapshot>(
            $"resources/{Escape(resourceId)}/monitoring",
            cancellationToken);

    private async Task<T?> GetOptionalAsync<T>(
        string path,
        CancellationToken cancellationToken)
    {
        var response = await httpClient.GetAsync(BuildUri(path), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<T>(response, cancellationToken);
    }

    private async Task<T> GetRequiredAsync<T>(
        string path,
        CancellationToken cancellationToken,
        params (string Name, string? Value)[] query)
    {
        var response = await httpClient.GetAsync(BuildUri(path, query), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await ReadRequiredAsync<T>(response, cancellationToken);
    }

    private static HttpClient CreateAuthenticatedHttpClient(
        Uri baseAddress,
        CloudShellResourceCredential credential,
        IEnumerable<string>? scopes)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentNullException.ThrowIfNull(credential);

        var options = new RemoteControlPlaneOptions
        {
            BaseAddress = baseAddress
        };
        if (scopes is not null)
        {
            options.Credential.Scopes = scopes.ToArray();
        }

        var handler = new ControlPlaneAuthenticationHandler(
            new CloudShellResourceControlPlaneCredential(credential),
            Options.Create(options))
        {
            InnerHandler = new HttpClientHandler()
        };

        return new HttpClient(handler)
        {
            BaseAddress = baseAddress
        };
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var value = await response.Content.ReadFromJsonAsync<T>(SerializerOptions, cancellationToken);
        return value ?? throw new InvalidOperationException("The control plane returned an empty response.");
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var problem = await ReadProblemAsync(response, cancellationToken);
        var message = problem?.Detail ?? problem?.Title;
        if (string.IsNullOrWhiteSpace(message))
        {
            message = $"The control plane returned {(int)response.StatusCode} ({response.ReasonPhrase}).";
        }

        if (!string.IsNullOrWhiteSpace(problem?.Code))
        {
            var error = new ControlPlaneError(problem.Code, message);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            {
                throw new ControlPlaneAccessDeniedException(error);
            }

            throw new ControlPlaneException(error);
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized ||
            ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400))
        {
            throw new UnauthorizedAccessException(message);
        }

        throw new ControlPlaneException(new ControlPlaneError(ControlPlaneErrorCodes.OperationFailed, message));
    }

    private static async Task<ProblemResponse?> ReadProblemAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<ProblemResponse>(
                SerializerOptions,
                cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string BuildUri(
        string path,
        params (string Name, string? Value)[] query)
    {
        return BuildUri(RoutePrefix, path, query);
    }

    private static string BuildUri(
        string routePrefix,
        string path,
        params (string Name, string? Value)[] query)
    {
        var uri = $"{routePrefix.TrimEnd('/')}/{path.TrimStart('/')}";
        var queryValues = query
            .Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .Select(item => $"{Escape(item.Name)}={Escape(item.Value!)}")
            .ToArray();
        return queryValues.Length == 0
            ? uri
            : $"{uri}?{string.Join('&', queryValues)}";
    }

    private static string? FormatPrincipalKinds(IReadOnlySet<ResourcePrincipalKind>? kinds) =>
        kinds is null || kinds.Count == 0
            ? null
            : string.Join(',', kinds.Select(kind => kind.ToString()));

    private static string RequireValue(string? value, string parameterName) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("A non-empty value is required.", parameterName)
            : value;

    private static string BuildResourceArtifactPath(string resourceId, string path) =>
        $"resources/{Escape(RequireValue(resourceId, nameof(resourceId)))}/artifacts/{path.TrimStart('/')}";

    private static string Escape(string value) =>
        Uri.EscapeDataString(value);

    private sealed class RemoteLogSession(
        RemoteControlPlane controlPlane,
        IReadOnlyList<string> sourceIds) : ILogSession
    {
        private readonly CancellationTokenSource lifetimeCancellation = new();
        private int status = (int)LogSourceSessionStatus.Active;

        public string Id { get; } = Guid.NewGuid().ToString("N");

        public IReadOnlyList<string> SourceIds { get; } = sourceIds;

        public LogSourceSessionStatus Status =>
            (LogSourceSessionStatus)Volatile.Read(ref status);

        public async Task<IReadOnlyList<LogSessionEntry>> ReadAsync(
            int maxEntries = 200,
            DateTimeOffset? before = null,
            CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Status == LogSourceSessionStatus.Closed, this);
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                lifetimeCancellation.Token,
                cancellationToken);
            return await controlPlane.ReadLogSessionAsync(
                SourceIds,
                maxEntries,
                before,
                linkedCancellation.Token);
        }

        public async IAsyncEnumerable<LogSessionEntry> StreamAsync(
            int initialEntries = 50,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Status == LogSourceSessionStatus.Closed, this);
            using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                lifetimeCancellation.Token,
                cancellationToken,
                controlPlane.connectionEnded,
                controlPlane.sessionEnded,
                controlPlane.principalChanged);
            await foreach (var entry in controlPlane.StreamLogSessionAsync(
                SourceIds,
                initialEntries,
                linkedCancellation.Token))
            {
                linkedCancellation.Token.ThrowIfCancellationRequested();
                yield return entry;
            }
        }

        public ValueTask DisposeAsync()
        {
            if ((LogSourceSessionStatus)Interlocked.Exchange(
                    ref status,
                    (int)LogSourceSessionStatus.Closed) != LogSourceSessionStatus.Closed)
            {
                lifetimeCancellation.Cancel();
                lifetimeCancellation.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }
}

file sealed record ResourceResponse(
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
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<ResourceLogSourceResponse>? LogSources,
    IReadOnlyList<ResourceCapabilityResponse>? Capabilities,
    IReadOnlyList<ResourceEndpointMappingResponse>? EndpointMappings,
    IReadOnlyList<ResourceEndpointNetworkMappingResponse>? EndpointNetworkMappings,
    IReadOnlyList<LoadBalancerEntrypointResponse>? LoadBalancerEntrypoints,
    IReadOnlyList<LoadBalancerRouteResponse>? LoadBalancerRoutes,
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

file sealed record ResourceObservabilityResponse(
    bool Logs,
    bool Traces,
    bool Metrics,
    string? OtlpEndpoint,
    string? OtlpProtocol,
    string? OtlpHeaders,
    string? ServiceName,
    IReadOnlyDictionary<string, string>? Attributes,
    IReadOnlyList<TelemetryScopeDescriptorResponse>? Scopes,
    IReadOnlyList<TelemetrySourceDescriptorResponse>? Sources);

file sealed record TelemetryScopeDescriptorResponse(
    string ScopeResourceId,
    string Name,
    string Kind,
    string? Description,
    string? DeploymentRevision,
    IReadOnlyDictionary<string, string>? Attributes);

file sealed record TelemetrySourceDescriptorResponse(
    string Id,
    string Name,
    TelemetrySignalKind Signals,
    TelemetrySourceKind Kind,
    string? Endpoint,
    string? Protocol,
    string? Description,
    IReadOnlyList<TelemetryScopeDescriptorResponse>? Scopes,
    IReadOnlyDictionary<string, string>? Attributes);

file sealed record ResourceEndpointResponse(
    string Name,
    string Protocol,
    bool IsExternal,
    ResourceExposureScope? Exposure,
    int? TargetPort);

file sealed record ResourceCapabilityResponse(
    string Id,
    IReadOnlyDictionary<string, string>? Metadata);

file sealed record ResourceLogSourceResponse(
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

file sealed record LogStorageResponse(LogStorageKind Kind);

file sealed record LogSourceConfigurationResponse(
    bool IsConfigurable,
    string? SchemaId);

file sealed record ResourceEndpointReferenceResponse(
    string ResourceId,
    string EndpointName);

file sealed record ResourceEndpointMappingResponse(
    string Id,
    string Name,
    ResourceEndpointReferenceResponse Source,
    ResourceEndpointReferenceResponse Target,
    string? NetworkResourceId,
    string? ProviderResourceId);

file sealed record ResourceEndpointNetworkMappingResponse(
    string Id,
    string Name,
    ResourceEndpointReferenceResponse Target,
    string Address,
    ResourceExposureScope Exposure,
    string? NetworkResourceId,
    string? ProviderResourceId,
    string? SourceEndpointName);

file sealed record LoadBalancerRouteResponse(
    string Id,
    string Name,
    LoadBalancerRouteKind Kind,
    string EntrypointName,
    LoadBalancerRouteMatchResponse Match,
    LoadBalancerRouteTargetResponse Target);

file sealed record LoadBalancerEntrypointResponse(
    string Name,
    ResourceEndpointProtocol Protocol,
    int Port,
    ResourceExposureScope Exposure,
    CertificateReferenceResponse? Certificate);

file sealed record CertificateReferenceResponse(
    string VaultResourceId,
    string CertificateName,
    string? Version);

file sealed record LoadBalancerRouteMatchResponse(
    string? Host,
    string? PathPrefix,
    int? Port);

file sealed record LoadBalancerRouteTargetResponse(
    string ResourceId,
    string? EndpointName,
    int? Port);

file sealed record ResourceActionResponse(
    string Id,
    string DisplayName,
    ResourceActionKind Kind,
    string? Description,
    string? RequiredPermission,
    ResourceActionDisplayStyle DisplayStyle,
    ResourceActionIcon Icon,
    bool RequiresConfirmation,
    string? Method,
    string? Href);

file sealed record ResourceIdentityBindingResponse(
    ResourceIdentityBindingKind Kind,
    string? Name,
    string? ProviderId,
    string? Subject,
    IReadOnlyList<string>? Scopes,
    IReadOnlyDictionary<string, string>? Claims);

file sealed record ResourceIdentityReferenceResponse(
    string ResourceId,
    string? Name);

file sealed record ResourcePrincipalReferenceResponse(
    ResourcePrincipalKind Kind,
    string Id,
    string? DisplayName,
    string? ProviderId,
    string? SourceResourceId,
    string? SourceIdentityName);

file sealed record ResourcePrincipalResponse(
    ResourcePrincipalReferenceResponse Reference,
    string DisplayName,
    string? Description,
    IReadOnlyDictionary<string, string>? Attributes);

file sealed record ResourcePermissionGrantResponse(
    ResourcePrincipalReferenceResponse? Principal,
    string TargetResourceId,
    string Permission);

file sealed record ResourcePermissionGrantStatusResponse(
    ResourcePermissionGrantResponse Grant,
    ResourcePermissionGrantEffectivenessState State,
    string? Detail,
    string? ProviderId,
    DateTimeOffset? ObservedAt);

file sealed record GrantResourcePermissionRequest(
    ResourcePrincipalReferenceResponse Principal,
    string TargetResourceId,
    string Permission);

file sealed record RevokeResourcePermissionRequest(
    ResourcePrincipalReferenceResponse Principal,
    string TargetResourceId,
    string Permission);

file sealed record ResourcePermissionEvaluationRequest(
    ResourceIdentityReferenceResponse Identity,
    string TargetResourceId,
    string Permission);

file sealed record ResourcePermissionEvaluationResponse(
    ResourceIdentityReferenceResponse Identity,
    ResourcePrincipalReferenceResponse? Principal,
    string TargetResourceId,
    string Permission,
    bool IsAllowed,
    ResourcePermissionGrantResponse? Grant);

file sealed record ResourceIdentityProvisioningDiagnosticResponse(
    ResourceIdentityProvisioningDiagnosticSeverity Severity,
    string Message,
    ResourceIdentityReferenceResponse? Identity,
    string? ProviderId);

file sealed record ResourceIdentityProvisioningResponse(
    string ProviderId,
    IReadOnlyList<ResourceIdentityProvisioningDiagnosticResponse>? Diagnostics);

file sealed record ResourceIdentityProviderSetupResponse(
    string ProviderId,
    IReadOnlyList<ResourceIdentityProvisioningDiagnosticResponse>? Diagnostics);

file sealed record ResourceIdentityProvisioningStatusResponse(
    ResourceIdentityReferenceResponse Identity,
    ResourceIdentityProvisioningState State,
    string? Detail,
    DateTimeOffset? ObservedAt);

file sealed record ResourceIdentityProvisioningStatusResultResponse(
    string ProviderId,
    IReadOnlyList<ResourceIdentityProvisioningStatusResponse>? Statuses,
    IReadOnlyList<ResourceIdentityProvisioningDiagnosticResponse>? Diagnostics);

file sealed record ResourceGroupResponse(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<string> ResourceIds);

file sealed record ResourceRegistrationResponse(
    string ResourceId,
    string ProviderId,
    string? ResourceGroupId,
    DateTimeOffset RegisteredAt,
    IReadOnlyList<string> DependsOn,
    ResourceIdentityBindingResponse? Identity,
    IReadOnlyDictionary<string, string>? Tags = null);

file sealed record CreateResourceGroupRequest(
    string Name,
    string? Description);

file sealed record CreateResourceRequest(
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

file sealed record RegisterResourceRequest(
    string ProviderId,
    string ResourceId,
    string? ResourceGroupId,
    IReadOnlyList<string>? DependsOn);

file sealed record AssignResourceGroupRequest(
    string? ResourceGroupId,
    IReadOnlyList<string>? DependsOn = null);

file sealed record SetResourceDependenciesRequest(IReadOnlyList<string> DependsOn);

file sealed record SetResourceIdentityRequest(ResourceIdentityBindingResponse? Identity);

file sealed record CreateContainerAppDeploymentRequest(
    string Image,
    string? TriggeredBy = null,
    int? RequestedReplicas = null);

file sealed record UpdateResourceReplicasRequest(
    int Replicas,
    bool RestartIfRunning = true,
    string? TriggeredBy = null);

file sealed record ResourceOperationCapabilitiesRequest(IReadOnlyList<string> ResourceIds);

file sealed record ResourceOperationCapabilitiesResponse(
    string ResourceId,
    bool CanManage,
    bool CanDelete,
    IReadOnlySet<string> ExecutableActionIds,
    IReadOnlyList<ResourceActionCapabilityResponse>? ResourceActionCapabilities);

file sealed record ResourceActionCapabilityResponse(
    string ActionId,
    bool CanExecute,
    string? Reason);

file sealed record ResourceProcedureResponse(
    string Message,
    bool RestartRequired = false,
    string? RestartResourceId = null,
    string? RestartMessage = null,
    bool RuntimeReconciliationRequired = false,
    string? RuntimeReconciliationResourceId = null,
    string? RuntimeReconciliationMessage = null,
    IReadOnlyList<ResourceProcedureSignalResponse>? Signals = null);

file sealed record ResourceProcedureSignalResponse(
    string Severity,
    string Message);

file sealed record DeploymentArtifactStoreStatusResponse(
    bool IsEnabled,
    string Kind,
    long MaxUploadBytes,
    IReadOnlyList<string> AllowedPackageKinds);

file sealed record DeploymentArtifactLayoutResponse(
    string ResourceTypeId,
    string Kind,
    string DisplayName,
    string Description,
    IReadOnlyList<string> PackageKinds,
    string? DefaultPackageKind,
    string? DefaultEntryPath,
    bool EntryPathRequired,
    bool IsDefault,
    IReadOnlyDictionary<string, string>? Metadata);

file sealed record CreateDeploymentArtifactUploadSessionRequest(
    string ResourceType,
    string ResourceName,
    string PackageKind,
    string? FileName = null,
    long? ContentLength = null,
    string? ContentSha256 = null,
    string? ArtifactLayoutKind = null);

file sealed record DeploymentArtifactUploadSessionResponse(
    string UploadId,
    DateTimeOffset ExpiresAt,
    long MaxUploadBytes,
    IReadOnlyList<string> AllowedPackageKinds);

file sealed record CompleteDeploymentArtifactUploadRequest(
    string? ContentSha256 = null);

file sealed record DeploymentArtifactRevisionResponse(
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

file sealed record ValidateDeploymentArtifactRequest(
    string ResourceType,
    string ResourceName,
    string ArtifactId,
    string RevisionId,
    string? EntryPath = null,
    string? ArtifactLayoutKind = null);

file sealed record LogSourceResponse(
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

file sealed record ResourceEventResponse(
    string ResourceId,
    string EventType,
    string Message,
    DateTimeOffset Timestamp,
    string? TriggeredBy,
    string Severity,
    string? TraceId,
    string? SpanId);

file sealed record CloudShellNotificationResponse(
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

file sealed record CreateCloudShellNotificationRequest(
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

file sealed record CloudShellNotificationActionResponse(
    string Id,
    string Label,
    CloudShellNotificationTargetResponse? Target,
    bool IsPrimary);

file sealed record CloudShellNotificationTargetResponse(
    string Href,
    string? Label = null);

file sealed record CloudShellNotificationActionRequest(
    string Id,
    string Label,
    CloudShellNotificationTargetRequest? Target = null,
    bool IsPrimary = false);

file sealed record CloudShellNotificationTargetRequest(
    string Href,
    string? Label = null);

file sealed record ResourceDeploymentRecordResponse(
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

file sealed record ResourceReplicaSlotStateResponse(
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

file sealed record LogEntryResponse(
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

file sealed record LogSessionEntryResponse(
    string SourceId,
    LogEntryResponse Entry);

file sealed record TraceIngestRequest(IReadOnlyList<TraceSpan> Spans);

file sealed record MetricIngestRequest(IReadOnlyList<MetricPoint> Points);

file sealed record UsageRecordRequest(IReadOnlyList<UsageSample> Samples);

sealed record ProblemResponse(string? Title, string? Detail, string? Code);

file static class RemoteControlPlaneMapper
{
    public static Resource ToResource(this ResourceResponse response) =>
        new(
            response.Id,
            response.Name,
            response.Kind,
            response.Provider,
            response.Region,
            response.State,
            response.Endpoints.Select(endpoint => endpoint.ToResourceEndpoint()).ToArray(),
            response.Version,
            response.LastUpdated,
            response.DependsOn,
            response.DetailRoute,
            response.ParentResourceId,
            response.TypeId,
            response.GetResourceActionResponses()
                .Select(action => action.ToResourceAction())
                .ToArray(),
            ResourceClass: response.ResourceClass,
            Attributes: response.Attributes,
            Capabilities: response.GetCapabilityResponses()
                .Select(capability => capability.ToResourceCapability())
                .ToArray(),
            EndpointMappings: response.GetEndpointMappingResponses()
                .Select(mapping => mapping.ToResourceEndpointMapping())
                .ToArray(),
            EndpointNetworkMappings: response.GetEndpointNetworkMappingResponses()
                .Select(mapping => mapping.ToResourceEndpointNetworkMapping())
                .ToArray(),
            LoadBalancerEntrypoints: response.GetLoadBalancerEntrypointResponses()
                .Select(entrypoint => entrypoint.ToLoadBalancerEntrypoint())
                .ToArray(),
            LoadBalancerRoutes: response.GetLoadBalancerRouteResponses()
                .Select(route => route.ToLoadBalancerRoute())
                .ToArray(),
            Identity: response.Identity?.ToResourceIdentityBinding(),
            Source: response.Source,
            ManagementMode: response.ManagementMode,
            Visibility: response.Visibility,
            OwnerResourceId: response.OwnerResourceId,
            CleanupBehavior: response.CleanupBehavior,
            DisplayName: response.DisplayName,
            Observability: response.Observability?.ToResourceObservability(),
            Tags: response.Tags,
            SystemLabels: response.SystemLabels,
            LogSources: response.GetLogSourceResponses()
                .Select(source => source.ToResourceLogSource())
                .ToArray());

    private static IReadOnlyList<ResourceLogSourceResponse> GetLogSourceResponses(
        this ResourceResponse response) =>
        response.LogSources ?? [];

    public static ResourceLogSource ToResourceLogSource(this ResourceLogSourceResponse response) =>
        new(
            response.Id,
            response.Name,
            response.Kind,
            response.Format,
            response.Storage.ToLogStorage(),
            response.Capabilities,
            response.Location,
            response.ProducerResourceId,
            response.Description,
            response.Origin,
            response.Configuration.ToLogSourceConfiguration(),
            response.Purpose,
            response.Availability);

    public static LogStorage ToLogStorage(this LogStorageResponse? response) =>
        response is null ? default : new LogStorage(response.Kind);

    public static LogSourceConfiguration ToLogSourceConfiguration(
        this LogSourceConfigurationResponse? response) =>
        response is null
            ? default
            : new LogSourceConfiguration(response.IsConfigurable, response.SchemaId);

    public static ResourceObservability ToResourceObservability(
        this ResourceObservabilityResponse response) =>
        new(
            response.Logs,
            response.Traces,
            response.Metrics,
            response.OtlpEndpoint,
            response.OtlpProtocol,
            response.OtlpHeaders,
            response.ServiceName,
            response.Attributes,
            response.Scopes?
                .Select(scope => scope.ToTelemetryScopeDescriptor())
                .ToArray(),
            response.Sources?
                .Select(source => source.ToTelemetrySourceDescriptor())
                .ToArray());

    public static TelemetryScopeDescriptor ToTelemetryScopeDescriptor(
        this TelemetryScopeDescriptorResponse response) =>
        new(
            response.ScopeResourceId,
            response.Name,
            response.Kind,
            response.Description,
            response.DeploymentRevision,
            response.Attributes);

    public static TelemetrySourceDescriptor ToTelemetrySourceDescriptor(
        this TelemetrySourceDescriptorResponse response) =>
        new(
            response.Id,
            response.Name,
            response.Signals,
            response.Kind,
            response.Endpoint,
            response.Protocol,
            response.Description,
            response.Scopes?
                .Select(scope => scope.ToTelemetryScopeDescriptor())
                .ToArray(),
            response.Attributes);

    public static ResourceEndpoint ToResourceEndpoint(this ResourceEndpointResponse response) =>
        ResourceEndpoint.Contract(
            response.Name,
            response.Protocol,
            response.Exposure ?? (response.IsExternal
                ? ResourceExposureScope.Public
                : ResourceExposureScope.Local),
            response.TargetPort);

    public static ResourceCapability ToResourceCapability(this ResourceCapabilityResponse response) =>
        new(response.Id, response.Metadata);

    public static ResourceEndpointReference ToResourceEndpointReference(
        this ResourceEndpointReferenceResponse response) =>
        new(response.ResourceId, response.EndpointName);

    public static ResourceEndpointMappingDefinition ToResourceEndpointMapping(
        this ResourceEndpointMappingResponse response) =>
        new(
            response.Id,
            response.Name,
            response.Source.ToResourceEndpointReference(),
            response.Target.ToResourceEndpointReference(),
            response.NetworkResourceId,
            response.ProviderResourceId);

    public static ResourceEndpointNetworkMapping ToResourceEndpointNetworkMapping(
        this ResourceEndpointNetworkMappingResponse response) =>
        new(
            response.Id,
            response.Name,
            response.Target.ToResourceEndpointReference(),
            response.Address,
            response.Exposure,
            response.NetworkResourceId,
            response.ProviderResourceId,
            response.SourceEndpointName);

    public static LoadBalancerRoute ToLoadBalancerRoute(this LoadBalancerRouteResponse response) =>
        new(
            response.Id,
            response.Name,
            response.Kind,
            response.EntrypointName,
            response.Match.ToLoadBalancerRouteMatch(),
            response.Target.ToLoadBalancerRouteTarget());

    public static LoadBalancerEntrypoint ToLoadBalancerEntrypoint(this LoadBalancerEntrypointResponse response) =>
        new(
            response.Name,
            response.Protocol,
            response.Port,
            response.Exposure,
            response.Certificate?.ToCertificateReference());

    public static CertificateReference ToCertificateReference(this CertificateReferenceResponse response) =>
        new(response.VaultResourceId, response.CertificateName, response.Version);

    public static LoadBalancerRouteMatch ToLoadBalancerRouteMatch(
        this LoadBalancerRouteMatchResponse response) =>
        new(response.Host, response.PathPrefix, response.Port);

    public static LoadBalancerRouteTarget ToLoadBalancerRouteTarget(
        this LoadBalancerRouteTargetResponse response) =>
        new(response.ResourceId, response.EndpointName, response.Port);

    public static ResourceAction ToResourceAction(this ResourceActionResponse response) =>
        new(
            response.Id,
            response.DisplayName,
            response.Kind,
            response.Description,
            new ResourceActionPresentation(
                response.DisplayStyle,
                response.Icon,
                response.RequiresConfirmation),
            response.RequiredPermission);

    public static ResourceIdentityBinding ToResourceIdentityBinding(
        this ResourceIdentityBindingResponse response) =>
        new(
            response.ProviderId,
            response.Subject,
            response.Scopes,
            response.Claims,
            response.Kind,
            response.Name);

    public static ResourceIdentityBindingResponse ToResponse(
        this ResourceIdentityBinding identity) =>
        new(
            identity.Kind,
            identity.Name,
            identity.ProviderId,
            identity.Subject,
            identity.IdentityScopes,
            identity.IdentityClaims);

    public static ResourceIdentityReferenceResponse ToResponse(
        this ResourceIdentityReference identity) =>
        new(identity.ResourceId, identity.Name);

    public static ResourceIdentityReference ToResourceIdentityReference(
        this ResourceIdentityReferenceResponse response) =>
        new(response.ResourceId, response.Name);

    public static ResourcePrincipalReference ToResourcePrincipalReference(
        this ResourcePrincipalReferenceResponse response) =>
        new(
            response.Kind,
            response.Id,
            response.DisplayName,
            response.ProviderId,
            response.SourceResourceId,
            response.SourceIdentityName);

    public static ResourcePrincipalReferenceResponse ToResponse(
        this ResourcePrincipalReference principal) =>
        new(
            principal.Kind,
            principal.Id,
            principal.DisplayName,
            principal.ProviderId,
            principal.SourceResourceId,
            principal.SourceIdentityName);

    public static ResourcePrincipal ToResourcePrincipal(
        this ResourcePrincipalResponse response) =>
        new(
            response.Reference.ToResourcePrincipalReference(),
            response.DisplayName,
            response.Description,
            response.Attributes);

    public static ResourcePermissionGrant ToResourcePermissionGrant(
        this ResourcePermissionGrantResponse response) =>
        new(
            response.Principal?.ToResourcePrincipalReference() ??
                throw new InvalidOperationException("Resource permission grant response did not include a principal."),
            response.TargetResourceId,
            response.Permission);

    public static ResourcePermissionEvaluation ToResourcePermissionEvaluation(
        this ResourcePermissionEvaluationResponse response) =>
        new(
            response.Identity.ToResourceIdentityReference(),
            response.TargetResourceId,
            response.Permission,
            response.IsAllowed,
            response.Grant?.ToResourcePermissionGrant());

    public static ResourcePermissionGrantStatus ToResourcePermissionGrantStatus(
        this ResourcePermissionGrantStatusResponse response) =>
        new(
            response.Grant.ToResourcePermissionGrant(),
            response.State,
            response.Detail,
            response.ProviderId,
            response.ObservedAt);

    public static ResourceIdentityProvisioningResult ToResourceIdentityProvisioningResult(
        this ResourceIdentityProvisioningResponse response) =>
        new(
            response.ProviderId,
            response.Diagnostics?
                .Select(diagnostic => diagnostic.ToResourceIdentityProvisioningDiagnostic())
                .ToArray());

    public static ResourceIdentityProvisioningDiagnostic ToResourceIdentityProvisioningDiagnostic(
        this ResourceIdentityProvisioningDiagnosticResponse response) =>
        new(
            response.Severity,
            response.Message,
            response.Identity?.ToResourceIdentityReference(),
            response.ProviderId);

    public static ResourceIdentityProviderSetupResult ToResourceIdentityProviderSetupResult(
        this ResourceIdentityProviderSetupResponse response) =>
        new(
            response.ProviderId,
            response.Diagnostics?
                .Select(diagnostic => diagnostic.ToResourceIdentityProvisioningDiagnostic())
                .ToArray());

    public static ResourceIdentityProvisioningStatusResult ToResourceIdentityProvisioningStatusResult(
        this ResourceIdentityProvisioningStatusResultResponse response) =>
        new(
            response.ProviderId,
            response.Statuses?
                .Select(status => status.ToResourceIdentityProvisioningStatus())
                .ToArray() ?? [],
            response.Diagnostics?
                .Select(diagnostic => diagnostic.ToResourceIdentityProvisioningDiagnostic())
                .ToArray());

    public static ResourceIdentityProvisioningStatus ToResourceIdentityProvisioningStatus(
        this ResourceIdentityProvisioningStatusResponse response) =>
        new(
            response.Identity.ToResourceIdentityReference(),
            response.State,
            response.Detail,
            response.ObservedAt);

    private static IReadOnlyCollection<ResourceActionResponse> GetResourceActionResponses(
        this ResourceResponse response) =>
        response.ResourceActions.Values.ToArray();

    private static IReadOnlyCollection<ResourceCapabilityResponse> GetCapabilityResponses(
        this ResourceResponse response) =>
        response.Capabilities?.ToArray() ?? [];

    private static IReadOnlyCollection<ResourceEndpointMappingResponse> GetEndpointMappingResponses(
        this ResourceResponse response) =>
        response.EndpointMappings?.ToArray() ?? [];

    private static IReadOnlyCollection<ResourceEndpointNetworkMappingResponse> GetEndpointNetworkMappingResponses(
        this ResourceResponse response) =>
        response.EndpointNetworkMappings?.ToArray() ?? [];

    private static IReadOnlyCollection<LoadBalancerRouteResponse> GetLoadBalancerRouteResponses(
        this ResourceResponse response) =>
        response.LoadBalancerRoutes?.ToArray() ?? [];

    private static IReadOnlyCollection<LoadBalancerEntrypointResponse> GetLoadBalancerEntrypointResponses(
        this ResourceResponse response) =>
        response.LoadBalancerEntrypoints?.ToArray() ?? [];

    public static ResourceGroup ToResourceGroup(this ResourceGroupResponse response) =>
        new(response.Id, response.Name, response.Description, response.ResourceIds);

    public static ResourceRegistration ToResourceRegistration(this ResourceRegistrationResponse response) =>
        new(
            response.ResourceId,
            response.ProviderId,
            response.ResourceGroupId,
            response.RegisteredAt,
            response.DependsOn,
            response.Identity?.ToResourceIdentityBinding(), response.Tags);

    public static ResourceOperationCapabilities ToCapabilities(
        this ResourceOperationCapabilitiesResponse response) =>
        new(
            response.ResourceId,
            response.CanManage,
            response.CanDelete,
            response.ExecutableActionIds,
            response.ResourceActionCapabilities?.Select(capability => capability.ToCapability()).ToArray() ??
                response.ExecutableActionIds
                    .Select(actionId => new ResourceActionCapability(actionId, true))
                    .ToArray());

    public static ResourceActionCapability ToCapability(
        this ResourceActionCapabilityResponse response) =>
        new(
            response.ActionId,
            response.CanExecute,
            response.Reason);

    public static ResourceProcedureResult ToProcedureResult(this ResourceProcedureResponse response) =>
        new(
            response.Message,
            response.RestartRequired,
            response.RestartResourceId,
            response.RestartMessage,
            response.RuntimeReconciliationRequired,
            response.RuntimeReconciliationResourceId,
            response.RuntimeReconciliationMessage,
            response.Signals?
                .Select(signal => new ResourceProcedureSignal(
                    ResourceSignalSeverityParser.FromName(signal.Severity),
                    signal.Message))
                .ToArray());

    public static DeploymentArtifactStoreStatus ToDeploymentArtifactStoreStatus(
        this DeploymentArtifactStoreStatusResponse response) =>
        new(
            response.IsEnabled,
            response.Kind,
            response.MaxUploadBytes,
            response.AllowedPackageKinds);

    public static DeploymentArtifactLayoutDescriptor ToDeploymentArtifactLayoutDescriptor(
        this DeploymentArtifactLayoutResponse response) =>
        new(
            response.ResourceTypeId,
            response.Kind,
            response.DisplayName,
            response.Description,
            response.PackageKinds,
            response.DefaultPackageKind,
            response.DefaultEntryPath,
            response.EntryPathRequired,
            response.IsDefault,
            response.Metadata);

    public static DeploymentArtifactUploadSession ToDeploymentArtifactUploadSession(
        this DeploymentArtifactUploadSessionResponse response) =>
        new(
            response.UploadId,
            response.ExpiresAt,
            response.MaxUploadBytes,
            response.AllowedPackageKinds);

    public static DeploymentArtifactRevision ToDeploymentArtifactRevision(
        this DeploymentArtifactRevisionResponse response) =>
        new(
            response.ArtifactId,
            response.RevisionId,
            response.PackageKind,
            response.ContentSha256,
            response.SizeBytes,
            response.CreatedAt,
            response.ArtifactLayoutKind,
            response.SourceKind,
            response.SourceVersion,
            response.CanRehydrate);

    public static LogSource ToLogSource(this LogSourceResponse response) =>
        new(
            response.Id,
            response.Name,
            response.Provider,
            response.SourceName,
            response.SourceKind,
            response.Kind,
            response.Format,
            response.Storage.ToLogStorage(),
            response.SupportsStreaming
                ? response.Capabilities | LogSourceCapabilities.Stream
                : response.Capabilities,
            response.ResourceId,
            response.ArtifactId,
            response.Location,
            response.ProducerResourceId,
            response.Description,
            response.Origin,
            response.Configuration.ToLogSourceConfiguration(),
            response.Purpose,
            response.Availability);

    public static LogEntry ToLogEntry(this LogEntryResponse response) =>
        new(
            response.Timestamp,
            response.Message,
            response.Severity,
            response.Source,
            response.EventId,
            response.Category,
            response.TraceId,
            response.SpanId,
            response.ExceptionSummary,
            response.Attributes);

    public static LogSessionEntry ToLogSessionEntry(this LogSessionEntryResponse response) =>
        new(response.SourceId, response.Entry.ToLogEntry());

    public static ResourceEvent ToResourceEvent(this ResourceEventResponse response) =>
        new(
            response.ResourceId,
            response.EventType,
            response.Message,
            response.Timestamp,
            response.TriggeredBy,
            ResourceSignalSeverityParser.FromName(response.Severity),
            response.TraceId,
            response.SpanId);

    public static CloudShellNotificationInstance ToNotification(
        this CloudShellNotificationResponse response) =>
        new(
            response.Id,
            response.RecipientKey,
            response.Title,
            response.Message,
            ResourceSignalSeverityParser.FromName(response.Severity),
            response.Status,
            response.CreatedAt,
            response.UpdatedAt,
            response.Source,
            response.ResourceId,
            response.EventType,
            response.EventId,
            response.CorrelationId,
            response.TemplateKey,
            response.ReadAt,
            response.AcknowledgedAt,
            response.DismissedAt,
            response.Actions?
                .Select(action => action.ToNotificationAction())
                .ToArray(),
            response.Attributes);

    public static CloudShellNotificationAction ToNotificationAction(
        this CloudShellNotificationActionResponse response) =>
        new(
            response.Id,
            response.Label,
            response.Target?.ToNotificationTarget(),
            response.IsPrimary);

    public static CloudShellNotificationTarget ToNotificationTarget(
        this CloudShellNotificationTargetResponse response) =>
        new(response.Href, response.Label);

    public static CloudShellNotificationActionRequest ToRequest(
        this CloudShellNotificationAction action) =>
        new(
            action.Id,
            action.Label,
            action.Target?.ToRequest(),
            action.IsPrimary);

    public static CloudShellNotificationTargetRequest ToRequest(
        this CloudShellNotificationTarget target) =>
        new(target.Href, target.Label);

    public static ResourceDeploymentRecord ToResourceDeploymentRecord(
        this ResourceDeploymentRecordResponse response) =>
        new(
            response.DeploymentId,
            response.OrchestratorId,
            response.SourceResourceId,
            response.ServiceId,
            response.RuntimeRevisionId,
            response.Status,
            response.StartedAt,
            response.CompletedAt,
            response.TriggeredBy,
            response.Cause,
            response.Message,
            response.Error,
            response.EnvironmentRevisionId,
            response.EnvironmentRevisionNumber,
            response.EnvironmentRevisionCreatedAt,
            response.EnvironmentRevisionStatus,
            response.BasedOnEnvironmentRevisionId,
            response.ProvisionedBy,
            response.ReplicaGroup,
            response.Definition);

    public static ResourceReplicaSlotState ToResourceReplicaSlotState(
        this ResourceReplicaSlotStateResponse response) =>
        new(
            response.ResourceId,
            response.SlotOrdinal,
            response.ServiceId,
            response.ReplicaGroupId,
            response.RuntimeRevisionId,
            response.Status,
            response.Detail,
            response.ObservedAt,
            response.LastAttemptedAt,
            response.LastCompletedAt,
            response.AttemptCount,
            response.TriggeredBy,
            response.LastResult);
}

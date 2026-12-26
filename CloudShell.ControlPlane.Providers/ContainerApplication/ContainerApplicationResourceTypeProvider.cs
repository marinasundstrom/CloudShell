using ResourceOrchestratorSessionAffinityMode = CloudShell.Abstractions.ResourceManager.ResourceOrchestratorSessionAffinityMode;

namespace CloudShell.ControlPlane.Providers;

public sealed class ContainerApplicationResourceTypeProvider :
    IResourceTypeProvider,
    IResourceChangeApplyProvider,
    IResourceDefinitionApplyProvider
{
    public static readonly ResourceClassId ClassId = "container";
    public static readonly ResourceTypeId ResourceTypeId = "application.container-app";
    public const string ProviderId = "applications.container-app";

    public static ResourceClassDefinition ClassDefinition { get; } = new(ClassId);

    public static class Attributes
    {
        public static readonly ResourceAttributeId ContainerImage = "container.image";
        public static readonly ResourceAttributeId ContainerRegistry = "container.registry";
        public static readonly ResourceAttributeId ContainerBuildContext = "container.buildContext";
        public static readonly ResourceAttributeId ContainerDockerfile = "container.dockerfile";
        public static readonly ResourceAttributeId ContainerReplicas = "container.replicas";
        public static readonly ResourceAttributeId ScalingEnabled = "container.scaling.enabled";
        public static readonly ResourceAttributeId MinReplicas = "container.scaling.minReplicas";
        public static readonly ResourceAttributeId MaxReplicas = "container.scaling.maxReplicas";
        public static readonly ResourceAttributeId IdleSeconds = "container.scaling.idleSeconds";
        public static readonly ResourceAttributeId RequestsPerReplica = "container.scaling.requestsPerReplica";
        public static readonly ResourceAttributeId MessagesPerReplica = "container.scaling.messagesPerReplica";
        public static readonly ResourceAttributeId SourceResourceId = "container.scaling.sourceResourceId";
        public static readonly ResourceAttributeId SourceSelector = "container.scaling.sourceSelector";
        public static readonly ResourceAttributeId EndpointRequests = "container.endpointRequests";
        public static readonly ResourceAttributeId RoutingSessionAffinityMode = "container.routing.sessionAffinity.mode";
        public static readonly ResourceAttributeId RoutingSessionAffinityCookieName = "container.routing.sessionAffinity.cookieName";
        public static readonly ResourceAttributeId RoutingSessionAffinityDurationSeconds = "container.routing.sessionAffinity.durationSeconds";
    }

    public static class Operations
    {
        public static readonly ResourceOperationId Start = "start";
        public static readonly ResourceOperationId Stop = "stop";
        public static readonly ResourceOperationId Restart = "restart";
        public static readonly ResourceOperationId UpdateImage = "container.image.update";
        public static readonly ResourceOperationId UpdateReplicas = "container.replicas.update";
    }

    public ResourceTypeId TypeId => ResourceTypeId;

    public ResourceTypeDefinition TypeDefinition { get; } = new(
        ResourceTypeId,
        ClassId,
        DefaultProviderId: ProviderId,
        Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeDefinition>
        {
            [Attributes.ContainerImage] = new(
                Required: true,
                RequiredMessage: "Container image is required.",
                Path: "image",
                ValueType: ResourceAttributeValueType.String),
            [Attributes.ContainerRegistry] = new(
                DefaultValue: "docker.io",
                Path: "registry",
                ValueType: ResourceAttributeValueType.String),
            [Attributes.ContainerBuildContext] = new(
                Path: "buildContext",
                ValueType: ResourceAttributeValueType.String),
            [Attributes.ContainerDockerfile] = new(
                Path: "dockerfile",
                ValueType: ResourceAttributeValueType.String),
            [Attributes.ContainerReplicas] = new(
                DefaultValue: 1,
                Path: "replicas",
                ValueType: ResourceAttributeValueType.Integer),
            [Attributes.ScalingEnabled] = new(Path: "scaling.enabled", ValueType: ResourceAttributeValueType.Boolean),
            [Attributes.MinReplicas] = new(Path: "scaling.minReplicas", ValueType: ResourceAttributeValueType.Integer),
            [Attributes.MaxReplicas] = new(Path: "scaling.maxReplicas", ValueType: ResourceAttributeValueType.Integer),
            [Attributes.IdleSeconds] = new(Path: "scaling.idleSeconds", ValueType: ResourceAttributeValueType.Integer),
            [Attributes.RequestsPerReplica] = new(Path: "scaling.requestsPerReplica", ValueType: ResourceAttributeValueType.Integer),
            [Attributes.MessagesPerReplica] = new(Path: "scaling.messagesPerReplica", ValueType: ResourceAttributeValueType.Integer),
            [Attributes.SourceResourceId] = new(Path: "scaling.sourceResourceId", ValueType: ResourceAttributeValueType.String),
            [Attributes.SourceSelector] = new(Path: "scaling.sourceSelector", ValueType: ResourceAttributeValueType.String),
            [Attributes.EndpointRequests] = ResourceAttributeDefinition.Collection(
                itemType: ResourceAttributeValueType.ComplexType,
                itemShapeId: NetworkingEndpointShapeIds.EndpointRequest,
                path: "endpoints"),
            [Attributes.RoutingSessionAffinityMode] = new(
                DefaultValue: "None",
                Path: "routing.sessionAffinity.mode",
                ValueType: ResourceAttributeValueType.String),
            [Attributes.RoutingSessionAffinityCookieName] = new(
                Path: "routing.sessionAffinity.cookieName",
                ValueType: ResourceAttributeValueType.String),
            [Attributes.RoutingSessionAffinityDurationSeconds] = new(
                Path: "routing.sessionAffinity.durationSeconds",
                ValueType: ResourceAttributeValueType.Integer)
        },
        Capabilities:
        [
            new(ResourceCommonCapabilityIds.EndpointSource),
            new(ResourceCommonCapabilityIds.EnvironmentVariables),
            new(ResourceCommonCapabilityIds.Monitoring),
            new(VolumeConsumerCapabilityProvider.CapabilityIdValue)
        ],
        Operations:
        [
            new(Operations.Start),
            new(Operations.Stop),
            new(Operations.Restart),
            new(Operations.UpdateImage),
            new(Operations.UpdateReplicas)
        ]);

    public bool CanValidate(Resource resource) =>
        resource.Type.TypeId == ResourceTypeId;

    public ValueTask<ResourceDefinitionValidationResult> ValidateAsync(
        Resource resource,
        ResourceProviderContext context,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(ResourceDefinitionValidationResult.FromDiagnostics(
            ValidateResolvedResource(resource)));

    public bool CanApply(ResourceChangeSet changes) =>
        changes.Resource.Type.TypeId == ResourceTypeId;

    public ValueTask<ResourceChangeApplyResult> ApplyChangesAsync(
        ResourceChangeSet changes,
        ResourceChangeApplyContext context,
        CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<ResourceDefinitionDiagnostic>(changes.Diagnostics);
        diagnostics.AddRange(ValidateExplicitState(changes.ProposedState));

        return ValueTask.FromResult(diagnostics.Any(diagnostic =>
            diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error)
                ? ResourceChangeApplyResult.Rejected(changes, diagnostics)
                : new ResourceChangeApplyResult(changes, changes.ProposedState, diagnostics));
    }

    public bool CanPlan(Resource resource) =>
        resource.Type.TypeId == ResourceTypeId;

    public ValueTask<ResourceDefinitionApplyPlan> PlanApplyAsync(
        Resource resource,
        ResourceDefinitionApplyContext context,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new ResourceDefinitionApplyPlan(
            resource,
            [
                new(
                    resource.EffectiveResourceId,
                    ResourceTypeId,
                    ResourceDefinitionApplyStepKind.AcceptDefinition,
                    "Accept container application definition.",
                    resource.ToDefinition()),
                new(
                    resource.EffectiveResourceId,
                    ResourceTypeId,
                    ResourceDefinitionApplyStepKind.MaterializeRuntime,
                    $"Materialize container application resource '{resource.Name}'.")
            ],
            []));

    private static IReadOnlyList<ResourceDefinitionDiagnostic> ValidateResolvedResource(
        Resource resource)
    {
        var diagnostics = new List<ResourceDefinitionDiagnostic>();
        ContainerScalingRules.Validate(id => resource.Attributes.GetString(id), diagnostics);
        if (ContainerScalingRules.Read(id => resource.Attributes.GetString(id)) is { } rules)
        {
            var app = new ContainerApplicationResource(resource);
            if (rules.RequestsPerReplica > 0 && !app.EndpointRequests.Any(e => e.Port > 0 &&
                (string.Equals(e.Protocol, "http", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(e.Name, "http", StringComparison.OrdinalIgnoreCase))))
                diagnostics.Add(ResourceDefinitionDiagnostic.Error("application.container.scalingEndpointMissing",
                    "Add an HTTP endpoint with a published port to use request scaling.", Attributes.EndpointRequests));
            if (app.SessionAffinity is not null)
                diagnostics.Add(ResourceDefinitionDiagnostic.Error("application.container.scalingAffinityUnsupported",
                    "Disable session affinity to use automatic scaling.", Attributes.RoutingSessionAffinityMode));
        }
        ValidateContainerImage(
            resource.Attributes.GetString(Attributes.ContainerImage),
            diagnostics);
        ValidateContainerReplicas(
            resource.Attributes.GetString(Attributes.ContainerReplicas),
            diagnostics);
        ValidateRoutingSessionAffinity(
            resource.Attributes.GetString(Attributes.RoutingSessionAffinityMode),
            resource.Attributes.GetString(Attributes.RoutingSessionAffinityCookieName),
            resource.Attributes.GetString(Attributes.RoutingSessionAffinityDurationSeconds),
            diagnostics);
        return diagnostics;
    }

    private static IReadOnlyList<ResourceDefinitionDiagnostic> ValidateExplicitState(
        ResourceState state)
    {
        var diagnostics = new List<ResourceDefinitionDiagnostic>();

        ContainerScalingRules.Validate(id => state.ResourceAttributes.GetValueOrDefault(id), diagnostics);
        if (state.ResourceAttributes.TryGetValue(Attributes.ContainerImage, out var image))
        {
            ValidateContainerImage(image, diagnostics);
        }

        if (state.ResourceAttributes.TryGetValue(Attributes.ContainerReplicas, out var replicas))
        {
            ValidateContainerReplicas(replicas, diagnostics);
        }

        state.ResourceAttributes.TryGetValue(Attributes.RoutingSessionAffinityMode, out var sessionAffinityMode);
        state.ResourceAttributes.TryGetValue(Attributes.RoutingSessionAffinityCookieName, out var sessionAffinityCookieName);
        state.ResourceAttributes.TryGetValue(Attributes.RoutingSessionAffinityDurationSeconds, out var sessionAffinityDurationSeconds);
        ValidateRoutingSessionAffinity(
            sessionAffinityMode,
            sessionAffinityCookieName,
            sessionAffinityDurationSeconds,
            diagnostics);

        return diagnostics;
    }

    private static void ValidateContainerImage(
        string? image,
        List<ResourceDefinitionDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(image))
        {
            diagnostics.Add(ResourceDefinitionDiagnostic.Error(
                "application.container.imageRequired",
                "Container image is required.",
                Attributes.ContainerImage));
        }
    }

    private static void ValidateContainerReplicas(
        string? replicas,
        List<ResourceDefinitionDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(replicas) &&
            (!int.TryParse(replicas, out var replicaCount) || replicaCount < 1))
        {
            diagnostics.Add(ResourceDefinitionDiagnostic.Error(
                "application.container.replicasInvalid",
                "Container replicas must be a positive integer.",
                Attributes.ContainerReplicas));
        }
    }

    private static void ValidateRoutingSessionAffinity(
        string? mode,
        string? cookieName,
        string? durationSeconds,
        List<ResourceDefinitionDiagnostic> diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(mode) &&
            !Enum.TryParse<ResourceOrchestratorSessionAffinityMode>(
                mode,
                ignoreCase: true,
                out var parsedMode))
        {
            diagnostics.Add(ResourceDefinitionDiagnostic.Error(
                "application.container.routingSessionAffinityModeInvalid",
                "Container app session affinity mode must be None, ClientIp, or Cookie.",
                Attributes.RoutingSessionAffinityMode));
            return;
        }

        var effectiveMode = string.IsNullOrWhiteSpace(mode)
            ? ResourceOrchestratorSessionAffinityMode.None
            : Enum.Parse<ResourceOrchestratorSessionAffinityMode>(
                mode,
                ignoreCase: true);
        if (effectiveMode == ResourceOrchestratorSessionAffinityMode.Cookie &&
            string.IsNullOrWhiteSpace(cookieName))
        {
            diagnostics.Add(ResourceDefinitionDiagnostic.Error(
                "application.container.routingSessionAffinityCookieNameRequired",
                "Container app cookie session affinity requires a cookie name.",
                Attributes.RoutingSessionAffinityCookieName));
        }

        if (!string.IsNullOrWhiteSpace(durationSeconds) &&
            (!int.TryParse(durationSeconds, out var seconds) || seconds < 1))
        {
            diagnostics.Add(ResourceDefinitionDiagnostic.Error(
                "application.container.routingSessionAffinityDurationInvalid",
                "Container app session affinity duration must be a positive integer.",
                Attributes.RoutingSessionAffinityDurationSeconds));
        }
    }

    internal static bool TryGetContainerHostResourceId(
        ResourceState state,
        out string containerHostResourceId)
    {
        foreach (var reference in state.StartupDependencies)
        {
            if (reference.TypeId is { } typeId &&
                IsContainerHostResourceType(typeId) &&
                reference.TryGetDependsOnResourceId(out containerHostResourceId))
            {
                return true;
            }
        }

        containerHostResourceId = string.Empty;
        return false;
    }

    internal static bool IsContainerHostResourceType(ResourceTypeId typeId) =>
        typeId == ContainerHostResourceTypeProvider.ResourceTypeId ||
        typeId == DockerHostResourceTypeProvider.ResourceTypeId;
}

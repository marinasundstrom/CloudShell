namespace CloudShell.ControlPlane.Providers;

public sealed class DevTunnelResourceTypeProvider :
    IResourceTypeProvider,
    IResourceChangeApplyProvider,
    IResourceDefinitionApplyProvider
{
    public static readonly ResourceClassId ClassId = "network";
    public static readonly ResourceTypeId ResourceTypeId = "cloudshell.networking.devTunnel";
    public const string ProviderId = "cloudshell.dev-tunnels";

    public static ResourceClassDefinition ClassDefinition { get; } = new(ClassId);

    public static class Attributes
    {
        public static readonly ResourceAttributeId AllowAnonymous = "devTunnel.allowAnonymous";
    }

    public ResourceTypeId TypeId => ResourceTypeId;

    public ResourceTypeDefinition TypeDefinition { get; } = new(
        ResourceTypeId,
        ClassId,
        DefaultProviderId: ProviderId,
        Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeDefinition>(new VirtualNetworkResourceTypeProvider().TypeDefinition.Attributes!)
        {
            ["tunnel.urlMode"] = new(DefaultValue: "temporary", ValueType: ResourceAttributeValueType.String),
            ["tunnel.reservationId"] = new(ValueType: ResourceAttributeValueType.String),
            ["tunnel.access"] = new(ValueType: ResourceAttributeValueType.String),
            [Attributes.AllowAnonymous] = new(DefaultValue: "false", ValueType: ResourceAttributeValueType.Boolean)
        },
        Capabilities:
        [
            new("networking.developmentTunnel"),
            new("networking.virtualNetwork"),
            new("networking.endpointProvider"),
            new("networking.provider"),
            new("networking.endpointMapper"),
            new("networking.ingress")
        ],
        Operations: [new(VirtualNetworkResourceTypeProvider.Operations.ReconcileEndpointMappings), new("startTunnel"), new("stopTunnel")]);

    public bool CanValidate(Resource resource) =>
        resource.Type.TypeId == ResourceTypeId;

    public ValueTask<ResourceDefinitionValidationResult> ValidateAsync(
        Resource resource,
        ResourceProviderContext context,
        CancellationToken cancellationToken = default)
    {
        var configuration = EndpointTunnelConfiguration.FromAttributes(resource.State.ResourceAttributes.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value));
        var error = configuration.Validate();
        return ValueTask.FromResult(ResourceDefinitionValidationResult.FromDiagnostics(error is null ? [] :
            [ResourceDefinitionDiagnostic.Error("tunnel.configurationInvalid", error, resource.EffectiveResourceId)]));
    }

    public bool CanApply(ResourceChangeSet changes) =>
        changes.Resource.Type.TypeId == ResourceTypeId;

    public ValueTask<ResourceChangeApplyResult> ApplyChangesAsync(
        ResourceChangeSet changes,
        ResourceChangeApplyContext context,
        CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<ResourceDefinitionDiagnostic>(changes.Diagnostics);
        var configuration = EndpointTunnelConfiguration.FromAttributes(changes.ProposedState.ResourceAttributes.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value));
        if (configuration.Validate() is { } error)
            diagnostics.Add(ResourceDefinitionDiagnostic.Error("tunnel.configurationInvalid", error, changes.Resource.EffectiveResourceId));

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
                    "Accept development tunnel definition.",
                    resource.ToDefinition())
            ],
            []));
}

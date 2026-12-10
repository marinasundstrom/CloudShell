namespace CloudShell.ControlPlane.Providers;

public abstract class DevTunnelOperationProvider(
    DevTunnelEndpointMappingProvisioner sessions,
    ResourceModelGraphEndpointMappingReconciler reconciler,
    bool stop) : IResourceOperationProvider, IResourceOperationProjector
{
    public ResourceOperationId OperationId => stop ? "stopTunnel" : "startTunnel";
    public ResourceDefinitionValueSource ResolutionLevel => ResourceDefinitionValueSource.TypeDefinition;
    public bool CanHandle(Resource resource, ResourceOperationResolution operation) =>
        resource.Type.TypeId == DevTunnelResourceTypeProvider.ResourceTypeId &&
        (resource.State.ProviderId ?? DevTunnelResourceTypeProvider.ProviderId) == DevTunnelResourceTypeProvider.ProviderId && operation.IsAvailable;
    public bool CanProject(Resource resource, ResourceOperationResolution operation) => CanHandle(resource, operation);
    public ValueTask<ResourceDefinitionValidationResult> ValidateAsync(Resource resource, ResourceOperationResolution operation,
        ResourceProviderContext context, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(ResourceDefinitionValidationResult.Success);
    public ValueTask<IResourceOperationProjection> ProjectAsync(Resource resource, ResourceOperationResolution operation,
        ResourceOperationProjectionContext context, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IResourceOperationProjection>(new Operation(
            context.ExecutionContext ?? new(resource), operation, sessions, reconciler, stop));

    private sealed class Operation(ResourceProjectionExecutionContext context, ResourceOperationResolution definition,
        DevTunnelEndpointMappingProvisioner sessions, ResourceModelGraphEndpointMappingReconciler reconciler, bool stop)
        : IResourceOperationExecutorProjection
    {
        public ResourceProjectionExecutionContext Context => context;
        public Resource Resource => context.Resource;
        public ResourceOperationResolution Definition => definition;
        public ResourceOperationId OperationId => definition.Id;
        public bool IsAvailable => true;
        public string? UnavailableReason => null;
        public ValueTask<bool> CanExecuteAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(true);
        public async ValueTask<ResourceOperationExecutionResult> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            if (stop)
            {
                await sessions.StopNetworkAsync(Resource.EffectiveResourceId, cancellationToken);
                return new(Resource, OperationId, []);
            }
            return new(Resource, OperationId, await reconciler.ReconcileEndpointMappingsAsync(Resource, context, cancellationToken));
        }
    }
}

public sealed class DevTunnelStartOperationProvider(DevTunnelEndpointMappingProvisioner sessions,
    ResourceModelGraphEndpointMappingReconciler reconciler) : DevTunnelOperationProvider(sessions, reconciler, false);
public sealed class DevTunnelStopOperationProvider(DevTunnelEndpointMappingProvisioner sessions,
    ResourceModelGraphEndpointMappingReconciler reconciler) : DevTunnelOperationProvider(sessions, reconciler, true);

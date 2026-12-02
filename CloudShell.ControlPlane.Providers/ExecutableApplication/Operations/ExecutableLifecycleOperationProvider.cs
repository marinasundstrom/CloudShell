namespace CloudShell.ControlPlane.Providers;

public sealed class ExecutableStopOperationProvider(IExecutableApplicationRuntimeController? controller = null, IProviderExecutionDispatcher? dispatcher = null)
    : ExecutableLifecycleOperationProvider(ExecutableApplicationResourceTypeProvider.Operations.Stop, controller, dispatcher);

public sealed class ExecutableRestartOperationProvider(IExecutableApplicationRuntimeController? controller = null, IProviderExecutionDispatcher? dispatcher = null)
    : ExecutableLifecycleOperationProvider(ExecutableApplicationResourceTypeProvider.Operations.Restart, controller, dispatcher);

public abstract class ExecutableLifecycleOperationProvider(ResourceOperationId operationId,
    IExecutableApplicationRuntimeController? controller, IProviderExecutionDispatcher? dispatcher)
    : IResourceOperationProvider, IResourceOperationProjector
{
    public ResourceOperationId OperationId => operationId;
    public ResourceDefinitionValueSource ResolutionLevel => ResourceDefinitionValueSource.TypeDefinition;
    public bool CanHandle(Resource resource, ResourceOperationResolution operation) =>
        resource.Type.TypeId == ExecutableApplicationResourceTypeProvider.ResourceTypeId && operation.IsAvailable;
    public bool CanProject(Resource resource, ResourceOperationResolution operation) => CanHandle(resource, operation);
    public ValueTask<ResourceDefinitionValidationResult> ValidateAsync(Resource resource, ResourceOperationResolution operation,
        ResourceProviderContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(ResourceDefinitionValidationResult.Success);
    public ValueTask<IResourceOperationProjection> ProjectAsync(Resource resource, ResourceOperationResolution operation,
        ResourceOperationProjectionContext context, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<IResourceOperationProjection>(new ExecutableLifecycleOperation(
            context.ExecutionContext ?? new ResourceProjectionExecutionContext(resource), operation,
            dispatcher ?? new InProcessProviderExecutionDispatcher([new ExecutableStopExecutionHandler(controller), new ExecutableRestartExecutionHandler(controller)]),
            controller is IExecutableApplicationLifecycleController ? null : "The host runtime does not support executable stop/restart operations."));
}

public sealed class ExecutableLifecycleOperation(ResourceProjectionExecutionContext context, ResourceOperationResolution definition,
    IProviderExecutionDispatcher dispatcher, string? unavailableReason) : IResourceOperationExecutorProjection
{
    public ResourceProjectionExecutionContext Context => context;
    public Resource Resource => context.Resource;
    public ResourceOperationResolution Definition => definition;
    public ResourceOperationId OperationId => definition.Id;
    public bool IsAvailable => definition.IsAvailable && UnavailableReason is null;
    public string? UnavailableReason => unavailableReason ?? definition.UnavailableReason;
    public ValueTask<bool> CanExecuteAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(IsAvailable);
    public async ValueTask<ResourceOperationExecutionResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (!IsAvailable) return new(Resource, OperationId, [ResourceDefinitionDiagnostic.Error(
            "application.executable.operationUnavailable", UnavailableReason ?? "The operation is unavailable.", OperationId)]);
        var instruction = OperationId == ExecutableApplicationResourceTypeProvider.Operations.Stop
            ? ProviderExecutionInstructionTypes.ExecutableApplicationStop : ProviderExecutionInstructionTypes.ExecutableApplicationRestart;
        var result = await dispatcher.ExecuteAsync(ProviderExecutionRequests.CreateForResource(Resource, OperationId.Value,
            instruction, [ProviderExecutionCapabilities.Processes], Context.Resources), cancellationToken);
        return result.ToResourceOperationExecutionResult(Resource, OperationId);
    }
}

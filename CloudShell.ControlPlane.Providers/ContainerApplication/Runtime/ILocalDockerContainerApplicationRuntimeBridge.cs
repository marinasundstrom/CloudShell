using CloudShell.Abstractions.ResourceManager;
using GraphResource = CloudShell.ResourceModel.Resource;

namespace CloudShell.ControlPlane.Providers;

public interface ILocalDockerContainerApplicationRuntimeBridge
{
    Task<ResourceDeploymentRevision> ObserveRevisionAsync(
        GraphResource resource, ResourceDeploymentRevision desired, CancellationToken cancellationToken) =>
        Task.FromResult(desired);

    Task<bool> RearmScalingAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    int? GetDemandReplicaCount(GraphResource resource) => null;

    Task UpdateScalingRulesAsync(string resourceId, ContainerScalingRules rules, CancellationToken token) => Task.CompletedTask;

    bool CanHandle(GraphResource resource);

    bool TryResolveDefinition(
        GraphResource resource,
        out LocalDockerContainerApplicationRuntimeDefinition definition);

    ContainerApplicationRuntimeStatus GetStatus(GraphResource resource);

    bool TryGetObservedStatus(
        GraphResource resource,
        out ContainerApplicationRuntimeStatus status);

    string? GetOperationUnavailableReason(
        GraphResource resource,
        ResourceOperationId operationId);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteLifecycleAsync(
        GraphResource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyImageAsync(
        GraphResource resource,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyReplicasAsync(
        GraphResource resource,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> PrepareOrchestratorServiceAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ReconcileOrchestratorServiceRoutingAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> TearDownOrchestratorServiceRoutingAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings,
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteOrchestratorServiceInstanceAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorServiceInstance instance,
        ResourceAction action,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        CancellationToken cancellationToken = default);
}

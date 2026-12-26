using CloudShell.Abstractions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GraphResource = CloudShell.ResourceModel.Resource;

namespace CloudShell.ControlPlane.Providers;

public sealed partial class LocalDockerContainerApplicationRuntimeBridge(
    ILocalContainerApplicationCommandRunner commandRunner,
    IOptions<LocalDockerContainerApplicationRuntimeOptions> options,
    IConfiguration configuration,
    IHostEnvironment? hostEnvironment = null,
    IContainerHostCommandPlatform? commandPlatform = null,
    IFileSystemVolumeMountResolver? volumeMountResolver = null,
    ResourceEnvironmentScope? environmentScope = null,
    IEnumerable<IAspNetCoreProjectRuntimeEnvironmentProvider>? aspNetCoreEnvironmentProviders = null,
    IEnumerable<IJavaScriptAppRuntimeEnvironmentProvider>? javaScriptEnvironmentProviders = null,
    IEnumerable<IJavaAppRuntimeEnvironmentProvider>? javaEnvironmentProviders = null,
    IEnumerable<IGoAppRuntimeEnvironmentProvider>? goEnvironmentProviders = null,
    IEnumerable<IPythonAppRuntimeEnvironmentProvider>? pythonEnvironmentProviders = null,
    IServiceScopeFactory? scopeFactory = null,
    ILogger<LocalDockerContainerApplicationRuntimeBridge>? logger = null,
    IHostApplicationLifetime? hostLifetime = null,
    IResourceStorage? resourceStorage = null) : ILocalDockerContainerApplicationRuntimeBridge, IAsyncDisposable, IDisposable
{
    private readonly IReadOnlyList<IAspNetCoreProjectRuntimeEnvironmentProvider> aspNetCoreEnvironmentProviders = aspNetCoreEnvironmentProviders?.ToArray() ?? [];
    private readonly IReadOnlyList<IJavaScriptAppRuntimeEnvironmentProvider> javaScriptEnvironmentProviders = javaScriptEnvironmentProviders?.ToArray() ?? [];
    private readonly IReadOnlyList<IJavaAppRuntimeEnvironmentProvider> javaEnvironmentProviders = javaEnvironmentProviders?.ToArray() ?? [];
    private readonly IReadOnlyList<IGoAppRuntimeEnvironmentProvider> goEnvironmentProviders = goEnvironmentProviders?.ToArray() ?? [];
    private readonly IReadOnlyList<IPythonAppRuntimeEnvironmentProvider> pythonEnvironmentProviders = pythonEnvironmentProviders?.ToArray() ?? [];
    private const string ReplicaGroupLabel = "cloudshell.replica-group-id";
    private const string RuntimeRevisionLabel = "cloudshell.runtime-revision-id";
    private readonly LocalDockerContainerApplicationRuntimeOptions options = options.Value;
    private readonly string? runtimeNameScope = FirstNonEmpty(
        options.Value.NameScope,
        ResolveRuntimeNameScope(configuration, hostEnvironment));
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, LocalDockerContainerApplicationRuntimeDefinition> resolvedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim nameResolutionGate = new(1, 1);
    private readonly object _statusGate = new();
    private readonly TimeSpan _statusProbeTimeout = TimeSpan.FromMilliseconds(
        configuration.GetValue<int?>("ReplicatedContainerHealth:RuntimeStatusProbeTimeoutMilliseconds") ?? 1_000);
    private readonly TimeSpan _statusCacheDuration = TimeSpan.FromMilliseconds(
        configuration.GetValue<int?>("ReplicatedContainerHealth:RuntimeStatusCacheMilliseconds") ?? 2_000);
    private readonly int _replicaCleanupLimit = Math.Max(
        1,
        configuration.GetValue<int?>("ReplicatedContainerHealth:RuntimeReplicaCleanupLimit") ?? 10);
    private readonly Dictionary<string, ObservedStatus> _observedStatuses =
        new(StringComparer.OrdinalIgnoreCase);

    public bool CanHandle(GraphResource resource) =>
        TryResolveDefinition(resource, out _);

    public bool TryResolveDefinition(
        GraphResource resource,
        out LocalDockerContainerApplicationRuntimeDefinition definition)
    {
        if (options.TryGetApplication(resource.EffectiveResourceId, out definition!))
        {
            definition = definition.ActiveSlots(hostEnvironment, resourceStorage);
            return true;
        }

        if (resource.Type.TypeId != ContainerApplicationResourceTypeProvider.ResourceTypeId ||
            string.IsNullOrWhiteSpace(resource.Attributes.GetString(
                ContainerApplicationResourceTypeProvider.Attributes.ContainerImage)))
        {
            definition = null!;
            return false;
        }

        if (resolvedNames.TryGetValue(resource.EffectiveResourceId, out definition!))
        {
            definition.ProjectPath = resource.Attributes.GetString(ResourceAttributeId.Create(ResourceAttributeNames.ProjectPath)) ?? string.Empty;
            return true;
        }
        definition = LocalDockerContainerApplicationRuntimeDefinition.CreateNamed(
            resource.EffectiveResourceId,
            resource.Name,
            environmentScope?.EnvironmentId ?? configuration["CloudShell:EnvironmentId"] ?? hostEnvironment?.EnvironmentName ?? "local",
            resource.Attributes.GetString(ResourceAttributeId.Create(ResourceAttributeNames.ProjectPath)),
            FirstNonEmpty(options.NameScope, configuration["CloudShell:RuntimeNameScope"], environmentScope?.InstanceId, runtimeNameScope),
            environmentScope?.InstanceId);
        return true;
    }

    public ContainerApplicationRuntimeStatus GetStatus(GraphResource resource)
    {
        if (!TryResolveDefinition(resource, out var definition))
        {
            return ContainerApplicationRuntimeStatus.Unknown;
        }

        if (ScalingRules(resource) is not null)
            return scalers.ContainsKey(resource.EffectiveResourceId)
                ? ContainerApplicationRuntimeStatus.Running : ContainerApplicationRuntimeStatus.Stopped;

        var now = DateTimeOffset.UtcNow;
        var resourceId = resource.EffectiveResourceId;
        var statusCacheDuration = definition.StatusCacheDuration ?? _statusCacheDuration;
        lock (_statusGate)
        {
            if (_observedStatuses.TryGetValue(resourceId, out var cached) &&
                now - cached.Timestamp <= statusCacheDuration)
            {
                return cached.Status;
            }
        }

        try { definition = Task.Run(() => ResolveContainerNamesAsync(resource, definition, CancellationToken.None)).GetAwaiter().GetResult(); }
        catch { return ContainerApplicationRuntimeStatus.Unknown; }
        var probe = ResolveStatus(resource, definition);
        var status = probe.Status;
        lock (_statusGate)
        {
            var lastStable = _observedStatuses.GetValueOrDefault(resourceId)?.LastStable;
            if (probe.IsTransient && lastStable is { } stable)
            {
                status = stable;
            }

            _observedStatuses[resourceId] = new(
                status, now, status == ContainerApplicationRuntimeStatus.Unknown ? lastStable : status);
        }

        return status;
    }

    public bool TryGetObservedStatus(
        GraphResource resource,
        out ContainerApplicationRuntimeStatus status)
    {
        status = ContainerApplicationRuntimeStatus.Unknown;
        if (!TryResolveDefinition(resource, out _))
        {
            return false;
        }

        lock (_statusGate)
        {
            if (!_observedStatuses.TryGetValue(resource.EffectiveResourceId, out var cached))
            {
                return false;
            }

            status = cached.Status;
            return true;
        }
    }

    private RuntimeStatusProbeResult ResolveStatus(
        GraphResource resource,
        LocalDockerContainerApplicationRuntimeDefinition definition)
    {
        var replicas = ResolveReplicas(resource);
        var running = 0;
        var stopped = 0;
        var statusProbeTimeout = definition.StatusProbeTimeout ?? _statusProbeTimeout;

        for (var replica = 1; replica <= replicas; replica++)
        {
            var result = commandRunner.ForResource(definition.ResourceId).Run(
                "docker",
                [
                    "container",
                    "inspect",
                    "--format",
                    "{{.State.Status}}",
                    LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, replica)
                ],
                throwOnError: false,
                timeout: statusProbeTimeout);
            if (result.ExitCode == LocalContainerApplicationCommandResult.TimeoutExitCode)
            {
                return RuntimeStatusProbeResult.Transient();
            }

            if (result.ExitCode == LocalContainerApplicationCommandResult.UnavailableExitCode)
            {
                return RuntimeStatusProbeResult.Unknown();
            }

            if (result.ExitCode != 0)
            {
                stopped++;
                continue;
            }

            switch (result.Output.Trim().ToLowerInvariant())
            {
                case "running":
                    running++;
                    break;
                case "created":
                case "exited":
                case "dead":
                    stopped++;
                    break;
                default:
                    return RuntimeStatusProbeResult.Unknown();
            }
        }

        if (running == replicas)
        {
            return RuntimeStatusProbeResult.Running();
        }

        return stopped == replicas
            ? RuntimeStatusProbeResult.Stopped()
            : RuntimeStatusProbeResult.Unknown();
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteLifecycleAsync(
        GraphResource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default)
    {
        var definition = ResolveDefinition(resource);
        var operationDescription = DescribeLifecycleOperation(operationId);
        try
        {
            if (operationId != ContainerApplicationResourceTypeProvider.Operations.Stop)
                await ResolveVolumeMountsAsync(resource, cancellationToken);
            if (operationId == ContainerApplicationResourceTypeProvider.Operations.Stop ||
                operationId == ContainerApplicationResourceTypeProvider.Operations.Restart)
                await StopScalerAsync(resource, disarm: operationId == ContainerApplicationResourceTypeProvider.Operations.Stop);
            definition = await ResolveContainerNamesAsync(resource, definition, cancellationToken);

            switch (operationId.ToString())
            {
                case ResourceActionIds.Start:
                    await StartAsync(definition, resource, cancellationToken);
                    ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Running);
                    break;
                case ResourceActionIds.Stop:
                    await RemoveAsync(definition, resource, cancellationToken);
                    ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Stopped);
                    break;
                case ResourceActionIds.Restart:
                    await RemoveAsync(definition, resource, cancellationToken);
                    await StartAsync(definition, resource, cancellationToken, cleanExistingReplicas: false);
                    ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Running);
                    break;
                default:
                    throw new NotSupportedException(
                        $"The local Docker container application runtime does not map graph operation '{operationId}' to a runtime operation.");
            }

            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [RuntimeFailed(resource, operationDescription, exception)];
        }
    }

    public string? GetOperationUnavailableReason(
        GraphResource resource,
        ResourceOperationId operationId)
    {
        if (operationId == ContainerApplicationResourceTypeProvider.Operations.Stop ||
            !RequiresIngress(resource) ||
            CreateSessionAffinityPolicyFromResource(resource)?.Mode !=
                ResourceOrchestratorSessionAffinityMode.ClientIp)
        {
            return null;
        }

        return $"Local Docker container app runtime does not support ClientIp session affinity for '{resource.EffectiveResourceId}'. Use Cookie affinity or disable session affinity.";
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyImageAsync(
        GraphResource resource,
        CancellationToken cancellationToken = default)
    {
        if (ScalingRules(resource) is not null && scalers.ContainsKey(resource.EffectiveResourceId))
            return await ExecuteLifecycleAsync(resource, ContainerApplicationResourceTypeProvider.Operations.Restart, cancellationToken);
        if (ScalingRules(resource) is not null) return [];
        var definition = ResolveDefinition(resource);
        try
        {
            definition = await ResolveContainerNamesAsync(resource, definition, cancellationToken);
            await ResolveVolumeMountsAsync(resource, cancellationToken);
            var desiredReplicas = ResolveReplicas(resource);
            var inspectedReplicas = await InspectReplicasAsync(
                definition,
                Math.Max(desiredReplicas, ResolveReplicaCleanupLimit(definition, resource)),
                cancellationToken);
            if (!inspectedReplicas.Any(replica => IsMaterialized(replica.Status)))
            {
                return [];
            }

            var image = ResolveImage(resource);
            await PublishImageAsync(definition, resource, image, cancellationToken);
            await EnsureContainerNetworkAsync(definition, cancellationToken);

            for (var replica = 1; replica <= desiredReplicas; replica++)
            {
                var status = inspectedReplicas.FirstOrDefault(candidate => candidate.Ordinal == replica)?.Status ??
                    RuntimeContainerStatus.Missing;
                if (IsMaterialized(status))
                {
                    await RemoveReplicaAsync(definition, replica, cancellationToken);
                }

                await commandRunner.ForResource(definition.ResourceId).RunAsync(
                    "docker",
                    await CreateRunArgumentsAsync(definition, resource, image, replica, cancellationToken),
                    cancellationToken);
            }

            await StartIngressAsync(
                definition,
                resource,
                cancellationToken,
                createWhenMissing: desiredReplicas > 1);

            foreach (var replica in inspectedReplicas
                         .Where(candidate => candidate.Ordinal > desiredReplicas && IsMaterialized(candidate.Status))
                         .OrderByDescending(candidate => candidate.Ordinal))
            {
                await RemoveReplicaAsync(definition, replica.Ordinal, cancellationToken);
            }

            ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Running);
            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [RuntimeFailed(resource, "applying image changes", exception)];
        }
    }

    private void ObserveStatus(string resourceId, ContainerApplicationRuntimeStatus status)
    {
        lock (_statusGate)
        {
            _observedStatuses[resourceId] = new(status, DateTimeOffset.UtcNow, status);
        }
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyReplicasAsync(
        GraphResource resource,
        CancellationToken cancellationToken = default)
    {
        if (ScalingRules(resource) is not null && scalers.ContainsKey(resource.EffectiveResourceId))
            return await ExecuteLifecycleAsync(resource, ContainerApplicationResourceTypeProvider.Operations.Restart, cancellationToken);
        if (ScalingRules(resource) is not null) return [];
        var definition = ResolveDefinition(resource);
        try
        {
            definition = await ResolveContainerNamesAsync(resource, definition, cancellationToken);
            await ResolveVolumeMountsAsync(resource, cancellationToken);
            var desiredReplicas = ResolveReplicas(resource);
            var inspectedReplicas = await InspectReplicasAsync(
                definition,
                Math.Max(desiredReplicas, ResolveReplicaCleanupLimit(definition, resource)),
                cancellationToken);
            if (!inspectedReplicas.Any(replica => IsMaterialized(replica.Status)))
            {
                return [];
            }

            var image = ResolveImage(resource);
            await EnsureContainerNetworkAsync(definition, cancellationToken);
            for (var replica = 1; replica <= desiredReplicas; replica++)
            {
                var status = inspectedReplicas.FirstOrDefault(candidate => candidate.Ordinal == replica)?.Status ??
                    RuntimeContainerStatus.Missing;
                if (!IsMaterialized(status))
                {
                    await commandRunner.ForResource(definition.ResourceId).RunAsync(
                        "docker",
                        await CreateRunArgumentsAsync(definition, resource, image, replica, cancellationToken),
                        cancellationToken);
                }
            }

            await StartIngressAsync(
                definition,
                resource,
                cancellationToken,
                createWhenMissing: desiredReplicas > 1);

            foreach (var replica in inspectedReplicas
                         .Where(candidate => candidate.Ordinal > desiredReplicas && IsMaterialized(candidate.Status))
                         .OrderByDescending(candidate => candidate.Ordinal))
            {
                await RemoveReplicaAsync(definition, replica.Ordinal, cancellationToken);
            }

            ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Running);
            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [RuntimeFailed(resource, "applying replica changes", exception)];
        }
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> PrepareOrchestratorServiceAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings,
        CancellationToken cancellationToken = default)
    {
        if (ScalingRules(resource) is not null) return [];
        var definition = ResolveDefinition(resource);
        try
        {
            definition = await ResolveContainerNamesAsync(resource, definition, cancellationToken);
            if (definition.AlternateReplicaProbePortStart.HasValue)
            {
                if (!TryResolveHttpEndpoint(resource, routingBindings, out var endpoint) ||
                    GetConnectivity(resource) != ContainerHostConnectivity.Local ||
                    DockerIngressReadiness.SelectChecks(resource.Capabilities
                        .Get<ResourceHealthCheckDefinitionSet>(ResourceHealthCheckCapabilityIds.HealthChecks)?.Checks ?? [], endpoint.Name).Count == 0)
                    throw new InvalidOperationException("Staged ingress requires local HTTP replicas with startup or health checks.");
                definition.ValidateSlots(ResolveReplicas(resource), endpoint.Port!.Value);
            }
            await PublishImageAsync(definition, resource, ResolveImage(resource), cancellationToken);
            await EnsureContainerNetworkAsync(definition, cancellationToken);
            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [RuntimeFailed(resource, "preparing orchestrator service runtime", exception)];
        }
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ReconcileOrchestratorServiceRoutingAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings,
        CancellationToken cancellationToken = default)
    {
        var definition = ResolveDefinition(resource);
        if (ScalingRules(resource) is not null) return [];
        var unsupportedAffinityDiagnostic = GetUnsupportedSessionAffinityDiagnostic(
            resource,
            routingBindings);
        if (unsupportedAffinityDiagnostic is not null)
        {
            return [unsupportedAffinityDiagnostic];
        }

        try
        {
            definition = await ResolveContainerNamesAsync(resource, definition, cancellationToken);
            await StartIngressAsync(
                definition.ForGroup(replicaGroup?.Id),
                resource,
                cancellationToken,
                createWhenMissing: ResolveReplicas(resource) > 1,
                replicaGroup: replicaGroup,
                routingBindings: routingBindings);
            ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Running);
            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [RuntimeFailed(resource, "reconciling orchestrator service routing", exception)];
        }
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> TearDownOrchestratorServiceRoutingAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings,
        CancellationToken cancellationToken = default)
    {
        var definition = ResolveDefinition(resource);
        try
        {
            definition = await ResolveContainerNamesAsync(resource, definition, cancellationToken);
            await RemoveIngressAsync(definition, cancellationToken);
            ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Running);
            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [RuntimeFailed(resource, "tearing down orchestrator service routing", exception)];
        }
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteOrchestratorServiceInstanceAsync(
        GraphResource resource,
        ResourceOrchestratorService service,
        ResourceOrchestratorServiceInstance instance,
        ResourceAction action,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        CancellationToken cancellationToken = default)
    {
        var definition = ResolveDefinition(resource);
        try
        {
            if (action.Kind == ResourceActionKind.Stop) await StopScalerAsync(resource, replicaGroup?.RuntimeRevisionId);
            definition = await ResolveContainerNamesAsync(resource, definition, cancellationToken);
            if (ScalingRules(resource) is { } rules)
            {
                if (action.Kind == ResourceActionKind.Start)
                    await StartScalerAsync(resource, definition, rules, cancellationToken);
                return [];
            }
            switch (action.Kind)
            {
                case ResourceActionKind.Start:
                    await StartReplicaAsync(
                        definition.ForGroup(replicaGroup?.Id),
                        resource,
                        ResolveImage(resource),
                        instance.ReplicaOrdinal,
                        cancellationToken,
                        replicaGroup: replicaGroup,
                        environmentVariables: service.Workload.WorkloadEnvironmentVariables);
                    break;
                case ResourceActionKind.Stop:
                    await RemoveReplicaAsync(
                        definition,
                        instance.ReplicaOrdinal,
                        replicaGroup,
                        cancellationToken);
                    if (definition.AlternateReplicaProbePortStart.HasValue && replicaGroup is not null)
                        await RemoveReplicaAsync(definition.OtherSlots(), instance.ReplicaOrdinal, replicaGroup, cancellationToken);
                    break;
                default:
                    throw new NotSupportedException(
                        $"The local Docker container application runtime does not map graph action '{action.Id}' to an orchestrator service instance operation.");
            }

            ObserveStatus(resource.EffectiveResourceId, ContainerApplicationRuntimeStatus.Running);
            return [];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [RuntimeFailed(
                resource,
                $"executing orchestrator service instance action '{action.Id}'",
                exception)];
        }
    }

    private async Task StartAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        CancellationToken cancellationToken,
        bool cleanExistingReplicas = true)
    {
        if (ScalingRules(resource) is { } rules)
        {
            await StartScalerAsync(resource, definition, rules, cancellationToken);
            return;
        }

        var image = ResolveImage(resource);
        await PublishImageAsync(definition, resource, image, cancellationToken);

        try
        {
            var replicas = ResolveReplicas(resource);
            if (cleanExistingReplicas)
            {
                await RemoveIngressAsync(definition, cancellationToken);
                await RemoveReplicasAsync(definition, ResolveReplicaCleanupLimit(definition, resource), cancellationToken);
            }

            await EnsureContainerNetworkAsync(definition, cancellationToken);
            for (var replica = 1; replica <= replicas; replica++)
            {
                await StartReplicaAsync(
                    definition,
                    resource,
                    image,
                    replica,
                    cancellationToken,
                    replaceExisting: false);
            }

            await StartIngressAsync(
                definition,
                resource,
                cancellationToken,
                reuseExisting: false);
        }
        catch
        {
            await RemoveAsync(definition, resource, cancellationToken);
            throw;
        }
    }

    private async Task StartReplicaAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        string image,
        int replica,
        CancellationToken cancellationToken,
        bool replaceExisting = true,
        ResourceOrchestratorReplicaGroup? replicaGroup = null,
        IReadOnlyList<EnvironmentVariableAssignment>? environmentVariables = null)
    {
        await ResolveVolumeMountsAsync(resource, cancellationToken);
        if (replaceExisting)
        {
            await RemoveReplicaAsync(definition, replica, cancellationToken);
        }

        await commandRunner.ForResource(definition.ResourceId).RunAsync(
            "docker",
            await CreateRunArgumentsAsync(definition, resource, image, replica, cancellationToken, replicaGroup, environmentVariables),
            cancellationToken);
    }

    private async Task PublishImageAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        string image,
        CancellationToken cancellationToken)
    {
        await BuildJavaProjectAsync(resource, cancellationToken);

        var buildContext = resource.Attributes.GetString(
            ContainerApplicationResourceTypeProvider.Attributes.ContainerBuildContext);
        if (!string.IsNullOrWhiteSpace(buildContext))
        {
            var arguments = new List<string>
            {
                "build",
                "-t",
                image
            };
            var dockerfile = resource.Attributes.GetString(
                ContainerApplicationResourceTypeProvider.Attributes.ContainerDockerfile);
            if (!string.IsNullOrWhiteSpace(dockerfile))
            {
                arguments.Add("-f");
                arguments.Add(ResolveDockerfilePath(dockerfile, buildContext));
            }

            arguments.Add(ResolvePath(buildContext));
            await RunMaterializationCommandAsync(
                definition,
                "docker",
                arguments,
                cancellationToken);
            return;
        }

        if (string.IsNullOrWhiteSpace(definition.ProjectPath))
        {
            return;
        }

        var (repository, tag) = SplitImage(image);
        await RunMaterializationCommandAsync(
            definition,
            "dotnet",
            [
                "publish",
                definition.ResolveProjectPath(hostEnvironment),
                "--os",
                definition.ContainerPublishOperatingSystem,
                "--arch",
                definition.ContainerPublishArchitecture,
                "/t:PublishContainer",
                $"-p:ContainerRepository={repository}",
                $"-p:ContainerImageTag={tag}"
            ],
            cancellationToken);

        string ResolvePath(string path) =>
            ResolveHostPath(path);

        string ResolveDockerfilePath(string dockerfile, string context) =>
            Path.IsPathRooted(dockerfile)
                ? dockerfile
                : Path.Combine(ResolvePath(context), dockerfile);
    }

    private async Task RunMaterializationCommandAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        string? workingDirectory = null)
    {
        var result = await commandRunner.ForResource(definition.ResourceId).RunAsync(
            fileName,
            arguments,
            cancellationToken,
            throwOnError: false,
            timeout: definition.MaterializationCommandTimeout,
            workingDirectory: workingDirectory);

        if (result.ExitCode == 0)
        {
            return;
        }

        var message = CreateMaterializationCommandFailureMessage(fileName, arguments, result);
        if (result.ExitCode == LocalContainerApplicationCommandResult.TimeoutExitCode)
        {
            throw new TimeoutException(message);
        }

        throw new InvalidOperationException(message);
    }

    private static string CreateMaterializationCommandFailureMessage(
        string fileName,
        IReadOnlyList<string> arguments,
        LocalContainerApplicationCommandResult result)
    {
        var command = string.Join(' ', new[] { fileName }.Concat(arguments));
        var reason = result.ExitCode switch
        {
            LocalContainerApplicationCommandResult.TimeoutExitCode => "timed out",
            LocalContainerApplicationCommandResult.UnavailableExitCode => "is unavailable",
            _ => $"failed with exit code {result.ExitCode.ToString(CultureInfo.InvariantCulture)}"
        };
        var detail = FirstNonEmpty(result.Error, result.Output);
        return string.IsNullOrWhiteSpace(detail)
            ? $"Command '{command}' {reason} while materializing the local Docker container app runtime."
            : $"Command '{command}' {reason} while materializing the local Docker container app runtime: {detail}";
    }

    private async Task BuildJavaProjectAsync(
        GraphResource resource,
        CancellationToken cancellationToken)
    {
        var projectPath = resource.Attributes.GetString(
            JavaAppResourceTypeProvider.Attributes.ProjectPath);
        if (string.IsNullOrWhiteSpace(projectPath))
        {
            return;
        }

        var startInfo = new JavaAppProcessCommandFactory()
            .CreateBuildStartInfo(resource, ResolveHostPath(projectPath));
        if (startInfo is null)
        {
            return;
        }

        await commandRunner.ForResource(resource.EffectiveResourceId).RunAsync(
            startInfo.FileName,
            startInfo.ArgumentList.ToArray(),
            cancellationToken,
            workingDirectory: startInfo.WorkingDirectory);
    }

    private string ResolveHostPath(string path) =>
        Path.IsPathRooted(path) || hostEnvironment is null
            ? path
            : Path.Combine(hostEnvironment.ContentRootPath, path);

    private async Task RemoveAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        CancellationToken cancellationToken)
    {
        await RemoveIngressAsync(definition, cancellationToken);
        await RemoveReplicasAsync(definition, ResolveReplicaCleanupLimit(definition, resource), cancellationToken);
    }

    private Task EnsureContainerNetworkAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        CancellationToken cancellationToken) =>
        commandRunner.ForResource(definition.ResourceId).RunAsync(
            "docker",
            ["network", "create", definition.ContainerNetworkName],
            cancellationToken,
            throwOnError: false);

    private Task RemoveIngressAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        CancellationToken cancellationToken) =>
        commandRunner.ForResource(definition.ResourceId).RunAsync(
            "docker",
            [
                "rm",
                "-f",
                LocalDockerContainerApplicationRuntimeConventions.CreateIngressContainerName(definition)
            ],
            cancellationToken,
            throwOnError: false);

    private async Task RemoveReplicasAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        int replicaCount,
        CancellationToken cancellationToken)
    {
        for (var replica = 1; replica <= replicaCount; replica++)
        {
            await RemoveReplicaAsync(definition, replica, cancellationToken);
        }
    }

    private Task RemoveReplicaAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        int replica,
        CancellationToken cancellationToken) =>
        commandRunner.ForResource(definition.ResourceId).RunAsync(
            "docker",
            [
                "rm",
                "-f",
                LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, replica)
            ],
            cancellationToken,
            throwOnError: false);

    private async Task RemoveReplicaAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        int replica,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        CancellationToken cancellationToken)
    {
        if (replicaGroup is null)
        {
            await RemoveReplicaAsync(definition, replica, cancellationToken);
            return;
        }

        var containerName = LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, replica);
        var currentReplicaGroup = await GetContainerLabelAsync(definition, containerName, ReplicaGroupLabel, cancellationToken);
        if (!string.Equals(currentReplicaGroup, replicaGroup.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await RemoveReplicaAsync(definition, replica, cancellationToken);
    }

    private async Task<IReadOnlyList<string>> CreateRunArgumentsAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        string image,
        int replica,
        CancellationToken cancellationToken,
        ResourceOrchestratorReplicaGroup? replicaGroup = null,
        IReadOnlyList<EnvironmentVariableAssignment>? environmentVariables = null)
    {
        var replicaResourceId = LocalDockerContainerApplicationRuntimeConventions.CreateReplicaResourceId(definition, replica);
        var replicaContainerName = LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, replica);
        var replicaName = $"Replica {replica.ToString(CultureInfo.InvariantCulture)}";
        var replicaCount = ResolveReplicas(resource);
        var demandScaling = ScalingRules(resource) is not null;
        var arguments = new List<string> { "run", "-d", "--name", replicaContainerName };
        if (demandScaling) arguments.AddRange(["--restart", "on-failure"]);
        else arguments.Add("--rm");
        arguments.AddRange(["--network", definition.ContainerNetworkName, "--network-alias",
            LocalDockerContainerApplicationRuntimeConventions.CreateReplicaNetworkAlias(definition, replica)]);
        if (!definition.AlternateReplicaProbePortStart.HasValue)
            arguments.AddRange(["--network-alias", resource.Name]);
        arguments.Add("--label");
        arguments.Add($"{ContainerHostRuntimeLabels.Role}=replica");
        arguments.Add("--label");
        arguments.Add($"{ContainerHostRuntimeLabels.Replica}={replica.ToString(CultureInfo.InvariantCulture)}");
        arguments.Add("--label");
        arguments.Add($"{ContainerHostRuntimeLabels.OwnerResourceId}={resource.EffectiveResourceId}");
        var replicaGroupId = replicaGroup?.Id ??
            LocalDockerContainerApplicationRuntimeConventions.ResolveReplicaGroupId(resource);
        if (!string.IsNullOrWhiteSpace(replicaGroupId))
        {
            arguments.Add("--label");
            arguments.Add($"{ReplicaGroupLabel}={replicaGroupId}");
        }

        var runtimeRevisionId = replicaGroup?.RuntimeRevisionId ??
            LocalDockerContainerApplicationRuntimeConventions.ResolveRuntimeRevisionId(resource);
        if (!string.IsNullOrWhiteSpace(runtimeRevisionId))
        {
            arguments.Add("--label");
            arguments.Add($"{RuntimeRevisionLabel}={runtimeRevisionId}");
        }

        if (TryResolveHttpEndpoint(resource, [], out var endpoint))
        {
            var hostPort = replicaCount == 1 && !demandScaling
                ? endpoint.Port!.Value
                : LocalDockerContainerApplicationRuntimeConventions.ResolveReplicaProbePort(
                    definition,
                    configuration,
                    replica,
                    endpoint.Port!.Value);
            arguments.Add("-p");
            arguments.Add(
                GetConnectivity(resource).FormatPort(hostPort, endpoint.TargetPort ?? endpoint.Port.Value));
        }

        arguments.Add("-e");
        arguments.Add($"CLOUDSHELL_RESOURCE_ID={replicaResourceId}");
        arguments.Add("-e");
        arguments.Add($"CLOUDSHELL_TELEMETRY_RESOURCE_ID={resource.EffectiveResourceId}");
        arguments.Add("-e");
        arguments.Add($"CLOUDSHELL_REPLICA_ORDINAL={replica.ToString(CultureInfo.InvariantCulture)}");
        arguments.Add("-e");
        arguments.Add($"OTEL_SERVICE_NAME={definition.ReplicaServiceNamePrefix}{replica.ToString(CultureInfo.InvariantCulture)}");
        arguments.Add("-e");
        arguments.Add($"OTEL_RESOURCE_ATTRIBUTES={CreateOtelResourceAttributes(definition, replicaResourceId, replicaContainerName, replicaName, replica, replicaCount, runtimeRevisionId)}");
        AddEnvironment(
            arguments,
            "CLOUDSHELL_TRACE_INGEST_ENDPOINT",
            ResolveRuntimeEndpoint(
                definition.TraceIngestEndpoint,
                configuration["Observability:TraceIngestEndpoint"],
                "api/control-plane/v1/traces/ingest"));
        AddEnvironment(
            arguments,
            "CLOUDSHELL_METRIC_INGEST_ENDPOINT",
            ResolveRuntimeEndpoint(
                definition.MetricIngestEndpoint,
                configuration["Observability:MetricIngestEndpoint"],
                "api/control-plane/v1/metrics/ingest"));
        var resolvedEnvironment = environmentVariables ?? await ContainerizedProjectEnvironmentVariables.ResolveAsync(
            resource, cancellationToken,
            aspNetCoreEnvironmentProviders, javaScriptEnvironmentProviders,
            javaEnvironmentProviders, goEnvironmentProviders, pythonEnvironmentProviders);
        foreach (var variable in resolvedEnvironment)
        {
            AddEnvironment(arguments, variable.Name,
                IsRuntimeConnectionEndpoint(variable.Name)
                    ? ResolveDockerReachableEndpoint(variable.Value)
                    : variable.Value);
        }

        foreach (var mount in await ResolveVolumeMountsAsync(resource, cancellationToken))
        {
            arguments.Add("--mount");
            arguments.Add(mount.DockerMountArgument);
        }
        arguments.Add(image);

        return arguments;
    }

    private async ValueTask<IReadOnlyList<ResolvedFileSystemVolumeMount>> ResolveVolumeMountsAsync(
        GraphResource resource, CancellationToken cancellationToken)
    {
        if (FileSystemVolumeMountResolver.GetMounts(resource).Count == 0) return [];
        if (volumeMountResolver is null)
            throw new InvalidOperationException("Volume attachment requires a host filesystem volume resolver.");
        return await volumeMountResolver.ResolveAsync(resource, cancellationToken);
    }

    private async Task<string?> GetContainerLabelAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        string containerName,
        string labelName,
        CancellationToken cancellationToken)
    {
        var result = await commandRunner.ForResource(definition.ResourceId).RunAsync(
            "docker",
            [
                "container",
                "inspect",
                "--format",
                $"{{{{ index .Config.Labels \"{labelName}\" }}}}",
                containerName
            ],
            cancellationToken,
            throwOnError: false,
            timeout: definition.StatusProbeTimeout ?? _statusProbeTimeout);
        if (result.ExitCode != 0)
        {
            return null;
        }

        var value = result.Output.Trim();
        return string.IsNullOrWhiteSpace(value) || string.Equals(value, "<no value>", StringComparison.OrdinalIgnoreCase)
            ? null
            : value;
    }

    private async Task StartIngressAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        CancellationToken cancellationToken,
        bool createWhenMissing = true,
        bool reuseExisting = true,
        ResourceOrchestratorReplicaGroup? replicaGroup = null,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition>? routingBindings = null)
    {
        var serviceRoutingBindings = routingBindings ?? [];
        if (!TryResolveHttpEndpoint(resource, serviceRoutingBindings, out var endpoint))
        {
            return;
        }

        var staged = definition.AlternateReplicaProbePortStart.HasValue;
        var marker = staged ? Guid.NewGuid().ToString("N") : null;
        if (staged)
            await CheckSlotsAsync(definition, resource, endpoint, replicaGroup, cancellationToken);

        var ingressDirectory = resourceStorage?.GetStateDirectory("ingress", resource.EffectiveResourceId)
            ?? definition.ResolveIngressConfigurationDirectory(hostEnvironment);
        var path = Path.Combine(ingressDirectory, "dynamic.yml");
        var previous = staged && File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
        var content = CreateIngressConfiguration(definition, resource, endpoint, replicaGroup, serviceRoutingBindings, marker);
        await PublishRoutesAsync(path, content, cancellationToken);
        if (reuseExisting)
        {
            var ingressStatus = await InspectContainerAsync(
                definition,
                LocalDockerContainerApplicationRuntimeConventions.CreateIngressContainerName(definition),
                cancellationToken);
            if (ingressStatus == RuntimeContainerStatus.Running)
            {
                if (staged)
                {
                    try
                    {
                        await ReloadRoutesAsync(definition, cancellationToken);
                        await WaitForIngressAsync(definition, resource, endpoint, cancellationToken, marker);
                    }
                    catch
                    {
                        if (previous is not null)
                        {
                            await PublishRoutesAsync(path, previous, CancellationToken.None);
                            await commandRunner.ForResource(definition.ResourceId).RunAsync("docker",
                                ["exec", definition.IngressContainerName, "mv", "/tmp/routes/previous.bak", "/tmp/routes/dynamic.yml"],
                                CancellationToken.None);
                            if (definition.ActiveRoute is { } route)
                                await WaitForIngressAsync(definition, resource, endpoint, CancellationToken.None, route.Marker);
                        }
                        throw;
                    }
                }
                return;
            }

            if (IsMaterialized(ingressStatus))
            {
                await commandRunner.ForResource(definition.ResourceId).RunAsync(
                    "docker",
                    ["start", LocalDockerContainerApplicationRuntimeConventions.CreateIngressContainerName(definition)],
                    cancellationToken);
                await WaitForIngressAsync(definition, resource, endpoint, cancellationToken);
                return;
            }
        }

        var routedReplicaCount = ResolveRoutedReplicaOrdinals(resource, replicaGroup).Count;
        if (!createWhenMissing && routedReplicaCount <= 1)
        {
            return;
        }

        if (routedReplicaCount <= 1)
        {
            return;
        }

        var hostPort = endpoint.Port!.Value;
        var arguments = new List<string>
        {
            "run",
            "-d",
            "--name",
            LocalDockerContainerApplicationRuntimeConventions.CreateIngressContainerName(definition),
            "--label",
            $"{ContainerHostRuntimeLabels.Role}=ingress",
            "--label",
            $"{ContainerHostRuntimeLabels.OwnerResourceId}={resource.EffectiveResourceId}",
            "--network",
            definition.ContainerNetworkName,
            "-p",
            $"{GetConnectivity(resource).FormatPort(hostPort, hostPort)}/tcp",
            "-v",
            $"{Path.GetFullPath(ingressDirectory)}:/etc/traefik/dynamic:ro",
        };
        if (staged) arguments.AddRange(["--network-alias", resource.Name, "--entrypoint", "/bin/sh"]);
        arguments.Add(FirstNonEmpty(configuration["ReplicatedContainerHealth:RuntimeIngressImage"], definition.IngressImage)!);
        if (staged)
            arguments.AddRange(["-ec", "mkdir -p /tmp/routes && " + CopyRoutes + " && exec traefik \"$@\"", "traefik"]);
        arguments.AddRange([
            staged ? "--providers.file.directory=/tmp/routes" : "--providers.file.directory=/etc/traefik/dynamic",
            "--providers.file.watch=true",
            $"--entrypoints.http.address=:{hostPort.ToString(CultureInfo.InvariantCulture)}"
        ]);

        await commandRunner.ForResource(definition.ResourceId).RunAsync(
            "docker",
            arguments,
            cancellationToken);
        await WaitForIngressAsync(definition, resource, endpoint, cancellationToken);
    }

    // Docker Desktop can expose changed bind-mounted contents without forwarding file watch events.
    private const string CopyRoutes = "cp /etc/traefik/dynamic/dynamic.yml /tmp/routes/next.tmp && mv /tmp/routes/next.tmp /tmp/routes/dynamic.yml";

    private Task ReloadRoutesAsync(LocalDockerContainerApplicationRuntimeDefinition definition, CancellationToken token) =>
        commandRunner.ForResource(definition.ResourceId).RunAsync("docker",
            ["exec", definition.IngressContainerName, "/bin/sh", "-ec",
                "cp /tmp/routes/dynamic.yml /tmp/routes/previous.bak && " + CopyRoutes], token);

    private async Task WaitForIngressAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        NetworkingEndpointRequestValue endpoint,
        CancellationToken cancellationToken,
        string? marker = null)
    {
        var declared = resource.Capabilities.Get<ResourceHealthCheckDefinitionSet>(
            ResourceHealthCheckCapabilityIds.HealthChecks);
        var checks = DockerIngressReadiness.SelectChecks(declared?.Checks ?? [], endpoint.Name);
        if (checks.Count == 0) return;

        try
        {
            var connectivity = GetConnectivity(resource);
            var host = connectivity.ServiceHost ?? connectivity.PortBindAddress switch
            {
                null or "0.0.0.0" => "127.0.0.1",
                "::" => "::1",
                var address => address
            };
            var target = new UriBuilder("http", host, endpoint.Port!.Value).Uri;
            using var client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            });
            await DockerIngressReadiness.WaitAsync(client, target, checks, TimeSpan.FromSeconds(30), cancellationToken, marker);
        }
        catch when (marker is null)
        {
            // Deployment rollback removes replica slots, but the bridge owns the ingress.
            await RemoveIngressAsync(definition, CancellationToken.None);
            throw;
        }
    }

    private async Task<IReadOnlyList<InspectedReplica>> InspectReplicasAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        int replicaCount,
        CancellationToken cancellationToken)
    {
        var replicas = new InspectedReplica[Math.Max(0, replicaCount)];
        for (var replica = 1; replica <= replicas.Length; replica++)
        {
            replicas[replica - 1] = new InspectedReplica(
                replica,
                await InspectContainerAsync(
                    definition,
                    LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, replica),
                    cancellationToken));
        }

        return replicas;
    }

    private async Task<RuntimeContainerStatus> InspectContainerAsync(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        string containerName,
        CancellationToken cancellationToken)
    {
        var result = await commandRunner.ForResource(definition.ResourceId).RunAsync(
            "docker",
            [
                "container",
                "inspect",
                "--format",
                "{{.State.Status}}",
                containerName
            ],
            cancellationToken,
            throwOnError: false,
            timeout: definition.StatusProbeTimeout ?? _statusProbeTimeout);
        if (result.ExitCode != 0)
        {
            return RuntimeContainerStatus.Missing;
        }

        return result.Output.Trim().ToLowerInvariant() switch
        {
            "running" => RuntimeContainerStatus.Running,
            "created" or "exited" or "dead" => RuntimeContainerStatus.Stopped,
            _ => RuntimeContainerStatus.Unknown
        };
    }

    private async Task CheckSlotsAsync(LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource, NetworkingEndpointRequestValue endpoint,
        ResourceOrchestratorReplicaGroup? group, CancellationToken token)
    {
        var checks = DockerIngressReadiness.SelectChecks(resource.Capabilities
            .Get<ResourceHealthCheckDefinitionSet>(ResourceHealthCheckCapabilityIds.HealthChecks)?.Checks ?? [], endpoint.Name);
        var slots = ResolveRoutedReplicaOrdinals(resource, group);
        if (checks.Count == 0 || slots.Count < 2 || GetConnectivity(resource) != ContainerHostConnectivity.Local)
            throw new InvalidOperationException("Staged ingress requires local HTTP replicas with startup or health checks.");

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false });
        await Task.WhenAll(slots.Select(ordinal =>
        {
            var port = LocalDockerContainerApplicationRuntimeConventions.ResolveReplicaProbePort(
                definition, configuration, ordinal, endpoint.Port!.Value);
            return DockerIngressReadiness.WaitAsync(client, new UriBuilder("http", "127.0.0.1", port).Uri,
                checks, TimeSpan.FromSeconds(30), token);
        }));
    }

    private static async Task PublishRoutesAsync(string path, string content, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, content, token);
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    private static string CreateIngressConfiguration(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource,
        NetworkingEndpointRequestValue endpoint,
        ResourceOrchestratorReplicaGroup? replicaGroup,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings, string? marker)
    {
        var targetPort = endpoint.TargetPort ?? endpoint.Port!.Value;
        var routedReplicas = ResolveRoutedReplicaOrdinals(resource, replicaGroup);
        var sessionAffinity = ResolveSessionAffinity(resource, endpoint, routingBindings);
        var builder = new StringBuilder();
        if (marker is not null)
        {
            var group = replicaGroup?.Id ?? LocalDockerContainerApplicationRuntimeConventions.ResolveReplicaGroupId(resource);
            var revision = replicaGroup?.RuntimeRevisionId ?? LocalDockerContainerApplicationRuntimeConventions.ResolveRuntimeRevisionId(resource);
            var route = new LocalDockerContainerApplicationRuntimeDefinition.Route(definition.IsAlternate, group, revision, marker);
            builder.AppendLine(LocalDockerContainerApplicationRuntimeDefinition.RoutePrefix + System.Text.Json.JsonSerializer.Serialize(route));
        }
        builder.AppendLine("http:");
        builder.AppendLine("  routers:");
        builder.AppendLine("    api-http:");
        builder.AppendLine("      entryPoints: [\"http\"]");
        builder.AppendLine("      rule: \"PathPrefix(`/`)\"");
        builder.AppendLine("      service: \"api-http\"");
        if (marker is not null)
        {
            builder.AppendLine("      middlewares: [route-id]");
            builder.AppendLine("  middlewares:");
            builder.AppendLine("    route-id:");
            builder.AppendLine("      headers:");
            builder.AppendLine("        customResponseHeaders:");
            builder.AppendLine($"          X-CloudShell-Route: {marker}");
        }
        builder.AppendLine("  services:");
        builder.AppendLine("    api-http:");
        builder.AppendLine("      loadBalancer:");
        builder.AppendLine("        servers:");
        foreach (var replica in routedReplicas)
        {
            builder.AppendLine(
                CultureInfo.InvariantCulture,
                $"          - url: \"http://{LocalDockerContainerApplicationRuntimeConventions.CreateReplicaNetworkAlias(definition, replica)}:{targetPort.ToString(CultureInfo.InvariantCulture)}\"");
        }

        if (sessionAffinity?.Mode == ResourceOrchestratorSessionAffinityMode.Cookie)
        {
            builder.AppendLine("        sticky:");
            builder.AppendLine("          cookie:");
            if (!string.IsNullOrWhiteSpace(sessionAffinity.CookieName))
            {
                builder.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"            name: \"{EscapeYamlString(sessionAffinity.CookieName)}\"");
            }

            if (sessionAffinity.DurationSeconds is { } durationSeconds)
            {
                builder.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"            maxAge: {Math.Max(1, durationSeconds).ToString(CultureInfo.InvariantCulture)}");
            }
        }

        return builder.ToString();
    }

    private static IReadOnlyList<int> ResolveRoutedReplicaOrdinals(
        GraphResource resource,
        ResourceOrchestratorReplicaGroup? replicaGroup)
    {
        if (replicaGroup is not null)
        {
            return replicaGroup.Instances
                .Select(instance => instance.ReplicaOrdinal)
                .Where(ordinal => ordinal > 0)
                .Distinct()
                .Order()
                .ToArray();
        }

        return Enumerable
            .Range(1, ResolveReplicas(resource))
            .ToArray();
    }

    private static ResourceOrchestratorSessionAffinityPolicy? ResolveSessionAffinity(
        GraphResource resource,
        NetworkingEndpointRequestValue endpoint,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings)
    {
        var routingBinding = routingBindings.FirstOrDefault(binding =>
            string.Equals(
                binding.SourceEndpoint.ResourceId,
                resource.EffectiveResourceId,
                StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                binding.SourceEndpoint.EndpointName,
                endpoint.Name,
                StringComparison.OrdinalIgnoreCase));
        if (routingBinding?.SessionAffinity is { } sessionAffinity &&
            sessionAffinity.Mode != ResourceOrchestratorSessionAffinityMode.None)
        {
            return sessionAffinity;
        }

        return CreateSessionAffinityPolicyFromResource(resource);
    }

    private static ResourceDefinitionDiagnostic? GetUnsupportedSessionAffinityDiagnostic(
        GraphResource resource,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings)
    {
        if (!TryResolveHttpEndpoint(resource, routingBindings, out var endpoint))
        {
            return null;
        }

        var sessionAffinity = ResolveSessionAffinity(resource, endpoint, routingBindings);
        return sessionAffinity?.Mode == ResourceOrchestratorSessionAffinityMode.ClientIp
            ? ResourceDefinitionDiagnostic.Error(
                "localDockerContainerApplication.sessionAffinityUnsupported",
                $"Local Docker container app runtime does not support ClientIp session affinity for '{resource.EffectiveResourceId}'. Use Cookie affinity or disable session affinity.",
                resource.EffectiveResourceId)
            : null;
    }

    private static ResourceOrchestratorSessionAffinityPolicy? CreateSessionAffinityPolicyFromResource(
        GraphResource resource)
    {
        var modeValue = resource.Attributes.GetString(
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityMode);
        if (string.IsNullOrWhiteSpace(modeValue) ||
            !Enum.TryParse<ResourceOrchestratorSessionAffinityMode>(
                modeValue,
                ignoreCase: true,
                out var mode) ||
            mode == ResourceOrchestratorSessionAffinityMode.None)
        {
            return null;
        }

        var durationValue = resource.Attributes.GetString(
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityDurationSeconds);
        var durationSeconds = int.TryParse(
            durationValue,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var parsedDuration) && parsedDuration > 0
                ? parsedDuration
                : (int?)null;
        return mode switch
        {
            ResourceOrchestratorSessionAffinityMode.Cookie =>
                ResourceOrchestratorSessionAffinityPolicy.Cookie(
                    resource.Attributes.GetString(
                        ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityCookieName),
                    durationSeconds),
            ResourceOrchestratorSessionAffinityMode.ClientIp =>
                ResourceOrchestratorSessionAffinityPolicy.ClientIp,
            _ => null
        };
    }

    private static string EscapeYamlString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private void AddEnvironment(
        List<string> arguments,
        string name,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        arguments.Add("-e");
        arguments.Add($"{name}={value}");
    }

    private static bool TryResolveHttpEndpoint(
        GraphResource resource,
        IReadOnlyList<ResourceOrchestratorServiceRoutingBindingDefinition> routingBindings,
        out NetworkingEndpointRequestValue endpoint)
    {
        var endpoints = resource.Attributes
            .GetObject<NetworkingEndpointRequestValue[]>(
                ContainerApplicationResourceTypeProvider.Attributes.EndpointRequests) ?? [];

        foreach (var routingBinding in routingBindings)
        {
            if (!string.Equals(
                    routingBinding.SourceEndpoint.ResourceId,
                    resource.EffectiveResourceId,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            endpoint = endpoints.FirstOrDefault(candidate =>
                string.Equals(
                    candidate.Name,
                    routingBinding.SourceEndpoint.EndpointName,
                    StringComparison.OrdinalIgnoreCase) &&
                IsHttpEndpoint(candidate))!;
            if (endpoint is { Port: > 0 })
            {
                return true;
            }
        }

        if (routingBindings.Count > 0)
        {
            endpoint = null!;
            return false;
        }

        endpoint = endpoints.FirstOrDefault(IsHttpEndpoint)!;
        return endpoint is { Port: > 0 };
    }

    private static bool IsHttpEndpoint(NetworkingEndpointRequestValue endpoint) =>
        string.Equals(endpoint.Name, "http", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(endpoint.Protocol, "http", StringComparison.OrdinalIgnoreCase);

    private static bool RequiresIngress(GraphResource resource) =>
        ResolveReplicas(resource) > 1 &&
        TryResolveHttpEndpoint(resource, [], out _);

    private ContainerHostConnectivity GetConnectivity(GraphResource resource) =>
        commandPlatform?.CreatePlan(resource.EffectiveResourceId).Connectivity ?? ContainerHostConnectivity.Local;

    private async Task<LocalDockerContainerApplicationRuntimeDefinition> ResolveContainerNamesAsync(
        GraphResource resource, LocalDockerContainerApplicationRuntimeDefinition candidate, CancellationToken cancellationToken)
    {
        if (options.TryGetApplication(resource.EffectiveResourceId, out var explicitDefinition)) return explicitDefinition.ActiveSlots(hostEnvironment, resourceStorage);
        if (resolvedNames.TryGetValue(resource.EffectiveResourceId, out var cached)) return cached;
        await nameResolutionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (resolvedNames.TryGetValue(resource.EffectiveResourceId, out cached)) return cached;
            var legacy = LocalDockerContainerApplicationRuntimeDefinition.CreateDefault(resource.EffectiveResourceId,
                candidate.ProjectPath, runtimeNameScope);
            var result = await commandRunner.ForResource(resource.EffectiveResourceId).RunAsync("docker",
                ["ps", "-a", "--format", "{{.Names}}"], cancellationToken, throwOnError: false,
                timeout: candidate.StatusProbeTimeout ?? _statusProbeTimeout).ConfigureAwait(false);
            if (result.ExitCode != 0)
                throw new InvalidOperationException("Container names could not be inspected; creation was stopped to avoid duplicate workloads.");
            var names = result.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            static bool Matches(string name, LocalDockerContainerApplicationRuntimeDefinition definition) =>
                name == definition.IngressContainerName ||
                (name.StartsWith(definition.ReplicaContainerNamePrefix, StringComparison.Ordinal) &&
                 int.TryParse(name[definition.ReplicaContainerNamePrefix.Length..], out var ordinal) && ordinal > 0);
            // The identity suffix survives a resource rename; adopt the existing readable prefix.
            var baseName = candidate.IngressContainerName[..^"-ingress".Length];
            var identitySuffix = baseName[baseName.LastIndexOf('-')..];
            var existingPrefixes = names.Select(name => System.Text.RegularExpressions.Regex.Match(name,
                    @"^(cloudshell-.*-[0-9a-f]{8})-(?:ingress|replica-[1-9][0-9]*)$"))
                .Where(match => match.Success && match.Groups[1].Value.EndsWith(identitySuffix, StringComparison.Ordinal))
                .Select(match => match.Groups[1].Value).Distinct().ToArray();
            if (existingPrefixes.Length > 1)
                throw new InvalidOperationException("Multiple container name families exist for this resource identity; reconcile them before continuing.");
            if (existingPrefixes.Length == 1)
            {
                candidate.IngressContainerName = existingPrefixes[0] + "-ingress";
                candidate.ReplicaContainerNamePrefix = existingPrefixes[0] + "-replica-";
                foreach (var name in names.Where(name => Matches(name, candidate)))
                {
                    var owner = await GetContainerLabelAsync(candidate, name, ContainerHostRuntimeLabels.OwnerResourceId, cancellationToken).ConfigureAwait(false);
                    if (!string.Equals(owner, resource.EffectiveResourceId, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("An existing container has conflicting ownership metadata; it cannot be adopted automatically.");
                }
            }
            var legacyNames = names.Where(name => Matches(name, legacy)).ToArray();
            if (legacyNames.Length > 0)
            {
                if (names.Any(name => Matches(name, candidate)))
                    throw new InvalidOperationException("Both legacy and current container names exist for this resource. Resolve the conflicting workloads before continuing.");
                foreach (var name in legacyNames.Where(name => name != legacy.IngressContainerName))
                {
                    var owner = await GetContainerLabelAsync(legacy, name, ContainerHostRuntimeLabels.OwnerResourceId, cancellationToken).ConfigureAwait(false);
                    if (!string.Equals(owner, resource.EffectiveResourceId, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("A legacy container name has missing or conflicting ownership metadata; it cannot be adopted automatically.");
                }
                if (legacyNames.All(name => name == legacy.IngressContainerName))
                    throw new InvalidOperationException("A legacy ingress container remains without owned replicas. Use an explicit runtime definition to reconcile it before changing names.");
                candidate = legacy;
            }
            resolvedNames[resource.EffectiveResourceId] = candidate;
            return candidate;
        }
        finally { nameResolutionGate.Release(); }
    }

    private LocalDockerContainerApplicationRuntimeDefinition ResolveDefinition(GraphResource resource) =>
        TryResolveDefinition(resource, out var definition)
            ? definition
            : throw new InvalidOperationException(
                $"No local Docker container application runtime is configured for resource '{resource.EffectiveResourceId}'.");

    private static string ResolveImage(GraphResource resource) =>
        resource.Attributes.GetString(ContainerApplicationResourceTypeProvider.Attributes.ContainerImage)
        ?? throw new InvalidOperationException(
            "The container app image must be set before sample runtime can start it.");

    private static int ResolveReplicas(GraphResource resource) =>
        int.TryParse(
            resource.Attributes.GetString(ContainerApplicationResourceTypeProvider.Attributes.ContainerReplicas),
            out var replicas)
            ? Math.Max(1, replicas)
            : 1;

    private static string CreateOtelResourceAttributes(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        string replicaResourceId,
        string replicaContainerName,
        string replicaName,
        int replica,
        int replicaCount,
        string runtimeRevisionId)
    {
        var replicaOrdinal = replica.ToString(CultureInfo.InvariantCulture);
        var totalReplicas = replicaCount.ToString(CultureInfo.InvariantCulture);
        return string.Join(
            ',',
            CreateOtelAttribute("service.instance.id", replicaResourceId),
            CreateOtelAttribute("cloudshell.resource.id", replicaResourceId),
            CreateOtelAttribute("cloudshell.resource.type", "runtime.container"),
            CreateOtelAttribute(TelemetryAttributeNames.ScopeResourceId, definition.ResourceId),
            CreateOtelAttribute(TelemetryAttributeNames.ScopeName, replicaName),
            CreateOtelAttribute(TelemetryAttributeNames.ScopeKind, "runtime"),
            CreateOtelAttribute(TelemetryAttributeNames.RuntimeReplicaOrdinal, replicaOrdinal),
            CreateOtelAttribute(TelemetryAttributeNames.RuntimeReplicaCount, totalReplicas),
            CreateOtelAttribute(TelemetryAttributeNames.RuntimeContainerName, replicaContainerName),
            CreateOtelAttribute(TelemetryAttributeNames.DeploymentRevision, runtimeRevisionId));
    }

    private static string CreateOtelAttribute(
        string name,
        string value) =>
        $"{name}={EscapeOtelAttributeValue(value)}";

    private static string EscapeOtelAttributeValue(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("=", "\\=", StringComparison.Ordinal);

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static bool IsRuntimeConnectionEndpoint(string name) =>
        name.StartsWith("services__", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("CLOUDSHELL_IDENTITY_TOKEN_ENDPOINT", StringComparison.OrdinalIgnoreCase) ||
        (name.EndsWith("_ENDPOINT", StringComparison.OrdinalIgnoreCase) &&
            (name.StartsWith("CLOUDSHELL_CONFIGURATION_", StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith("CLOUDSHELL_SECRETS_", StringComparison.OrdinalIgnoreCase)));

    private static string? ResolveDockerReachableEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Host is not ("localhost" or "127.0.0.1" or "::1" or "0.0.0.0" or "::"))
        {
            return endpoint;
        }

        var builder = new UriBuilder(uri)
        {
            Host = "host.docker.internal"
        };
        return builder.Uri.AbsoluteUri;
    }

    private string? ResolveRuntimeEndpoint(
        string? explicitEndpoint,
        string? configuredEndpoint,
        string relativePath)
    {
        var endpoint = FirstNonEmpty(explicitEndpoint, configuredEndpoint);
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            return ResolveDockerReachableEndpoint(endpoint);
        }

        var controlPlaneEndpoint = ResolveCloudShellEndpoint();
        if (string.IsNullOrWhiteSpace(controlPlaneEndpoint))
        {
            return null;
        }

        return $"{ResolveDockerReachableEndpoint(controlPlaneEndpoint)!.TrimEnd('/')}/{relativePath.TrimStart('/')}";
    }

    private string? ResolveCloudShellEndpoint() =>
        FirstHttpEndpoint(configuration["Observability:Endpoint"]) ??
        FirstHttpEndpoint(configuration["urls"]) ??
        FirstHttpEndpoint(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) ??
        (configuration.GetValue<int?>("PORT") is { } port
            ? $"http://localhost:{port.ToString(CultureInfo.InvariantCulture)}"
            : null);

    private static string? ResolveRuntimeNameScope(
        IConfiguration configuration,
        IHostEnvironment? hostEnvironment)
    {
        var configuredScope = FirstNonEmpty(
            configuration["CloudShell:RuntimeNameScope"],
            configuration["CloudShell:EnvironmentId"],
            configuration["CloudShell:EnvironmentName"]);
        if (!string.IsNullOrWhiteSpace(configuredScope))
        {
            return configuredScope;
        }

        var material = string.Join(
            "|",
            new[]
            {
                hostEnvironment?.ContentRootPath,
                FirstHttpEndpoint(configuration["urls"]),
                FirstHttpEndpoint(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")),
                configuration.GetValue<int?>("PORT")?.ToString(CultureInfo.InvariantCulture)
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
        return string.IsNullOrWhiteSpace(material)
            ? null
            : CreateShortRuntimeScope(material);
    }

    private static string CreateShortRuntimeScope(string material)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(material));
        return $"rt-{Convert.ToHexString(hash, 0, 5).ToLowerInvariant()}";
    }

    private static string? FirstHttpEndpoint(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        foreach (var candidate in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var uri) &&
                uri.Scheme is "http" or "https")
            {
                return uri.GetLeftPart(UriPartial.Authority);
            }
        }

        return null;
    }

    private int ResolveReplicaCleanupLimit(
        LocalDockerContainerApplicationRuntimeDefinition definition,
        GraphResource resource) =>
        Math.Max(ResolveReplicas(resource), definition.ReplicaCleanupLimit ?? _replicaCleanupLimit);

    private static (string Repository, string Tag) SplitImage(string image)
    {
        var separator = image.LastIndexOf(':');
        if (separator <= 0 || separator == image.Length - 1)
        {
            return (image, "latest");
        }

        return (image[..separator], image[(separator + 1)..]);
    }

    private static string DescribeLifecycleOperation(ResourceOperationId operationId) =>
        operationId.ToString() switch
        {
            ResourceActionIds.Start => "starting the app",
            ResourceActionIds.Stop => "stopping the app",
            ResourceActionIds.Restart => "restarting the app",
            _ => $"executing resource operation '{operationId}'"
        };

    private static ResourceDefinitionDiagnostic RuntimeFailed(
        GraphResource resource,
        string operationDescription,
        Exception exception) =>
        ResourceDefinitionDiagnostic.Error(
            "localDockerContainerApplication.runtimeFailed",
            $"Local Docker container app runtime failed while {operationDescription} for '{resource.EffectiveResourceId}': {exception.Message}",
            resource.EffectiveResourceId);

    private sealed record ObservedStatus(
        ContainerApplicationRuntimeStatus Status,
        DateTimeOffset Timestamp,
        ContainerApplicationRuntimeStatus? LastStable);

    private sealed record RuntimeStatusProbeResult(
        ContainerApplicationRuntimeStatus Status,
        bool IsTransient = false)
    {
        public static RuntimeStatusProbeResult Running() =>
            new(ContainerApplicationRuntimeStatus.Running);

        public static RuntimeStatusProbeResult Stopped() =>
            new(ContainerApplicationRuntimeStatus.Stopped);

        public static RuntimeStatusProbeResult Unknown() =>
            new(ContainerApplicationRuntimeStatus.Unknown);

        public static RuntimeStatusProbeResult Transient() =>
            new(ContainerApplicationRuntimeStatus.Unknown, IsTransient: true);
    }

    private sealed record InspectedReplica(
        int Ordinal,
        RuntimeContainerStatus Status);

    private static bool IsMaterialized(RuntimeContainerStatus status) =>
        status is RuntimeContainerStatus.Running or RuntimeContainerStatus.Stopped or RuntimeContainerStatus.Unknown;

    private enum RuntimeContainerStatus
    {
        Missing,
        Running,
        Stopped,
        Unknown
    }
}

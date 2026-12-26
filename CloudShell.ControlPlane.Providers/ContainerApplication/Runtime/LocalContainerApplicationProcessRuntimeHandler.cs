using CloudShell.Abstractions.Observability;
using CloudShell.Abstractions.Logs;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.ResourceModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using ResourceManagerClass = CloudShell.Abstractions.ResourceManager.ResourceClass;
using ResourceManagerResource = CloudShell.Abstractions.ResourceManager.Resource;
using ResourceManagerState = CloudShell.Abstractions.ResourceManager.ResourceState;

namespace CloudShell.ControlPlane.Providers;

public sealed class LocalContainerApplicationProcessRuntimeOptions
{
    private readonly Dictionary<string, LocalContainerApplicationProcessDefinition> applications =
        new(StringComparer.OrdinalIgnoreCase);

    public IDictionary<string, LocalContainerApplicationProcessDefinition> Applications => applications;

    public LocalContainerApplicationProcessRuntimeOptions AddProject(
        string resourceId,
        string projectPath,
        Action<LocalContainerApplicationProcessDefinition>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectPath);

        var definition = new LocalContainerApplicationProcessDefinition
        {
            ProjectPath = Path.GetFullPath(projectPath)
        };
        configure?.Invoke(definition);
        applications[resourceId] = definition;
        return this;
    }
}

public sealed class LocalContainerApplicationProcessDefinition
{
    public string ProjectPath { get; set; } = string.Empty;

    public string? WorkingDirectory { get; set; }

    public string DotNetExecutable { get; set; } = "dotnet";

    public string HealthPath { get; set; } = "/health";

    public int? IngressPort { get; set; }

    public int? ReplicaPortStart { get; set; }

    public string ReplicaServiceNamePrefix { get; set; } = "container-app-replica-";

    public string? TraceIngestEndpoint { get; set; }

    public string? MetricIngestEndpoint { get; set; }

    public TimeSpan ReplicaStartTimeout { get; set; } = TimeSpan.FromSeconds(60);

    public IDictionary<string, string?> Environment { get; } =
        new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
}

public sealed class LocalContainerApplicationProcessRuntimeHandler(
    LocalContainerApplicationProcessRuntimeBridge bridge,
    IOptions<LocalContainerApplicationProcessRuntimeOptions> options) :
    IContainerApplicationRuntimeHandler
{
    private const string RuntimeUnavailableDiagnosticCode =
        "application.container.localProcessRuntimeUnavailable";
    private const string RuntimeUnsupportedOperationDiagnosticCode =
        "application.container.localProcessRuntimeUnsupportedOperation";
    private readonly LocalContainerApplicationProcessRuntimeOptions options = options.Value;

    public ContainerApplicationRuntimeStatus GetStatus(Resource resource) =>
        TryGetDefinition(resource, out _)
            ? bridge.GetStatus(resource.EffectiveResourceId)
            : ContainerApplicationRuntimeStatus.Unknown;

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteLifecycleAsync(
        Resource resource,
        ResourceOperationId operationId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetDefinition(resource, out var definition))
        {
            return RuntimeUnavailable(resource);
        }

        if (operationId != ContainerApplicationResourceTypeProvider.Operations.Stop &&
            ContainerScalingRules.Read(id => resource.Attributes.GetString(id)) is not null)
        {
            return [ResourceDefinitionDiagnostic.Error(RuntimeUnsupportedOperationDiagnosticCode,
                "Automatic scaling requires the Docker container app runtime.", resource.EffectiveResourceId)];
        }

        if (string.Equals(operationId.Value, ResourceActionIds.Start, StringComparison.OrdinalIgnoreCase))
        {
            return await bridge.StartAsync(resource, definition, cancellationToken);
        }

        if (string.Equals(operationId.Value, ResourceActionIds.Stop, StringComparison.OrdinalIgnoreCase))
        {
            return await bridge.StopAsync(resource, cancellationToken);
        }

        if (string.Equals(operationId.Value, ResourceActionIds.Restart, StringComparison.OrdinalIgnoreCase))
        {
            return await bridge.RestartAsync(resource, definition, cancellationToken);
        }

        return
        [
            ResourceDefinitionDiagnostic.Error(
                RuntimeUnsupportedOperationDiagnosticCode,
                $"The local container application process runtime does not support operation '{operationId}'.",
                resource.EffectiveResourceId)
        ];
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyImageAsync(
        Resource resource,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetDefinition(resource, out var definition))
        {
            return RuntimeUnavailable(resource);
        }

        return await bridge.RestartAsync(resource, definition, cancellationToken);
    }

    public async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ApplyReplicasAsync(
        Resource resource,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetDefinition(resource, out var definition))
        {
            return RuntimeUnavailable(resource);
        }

        return await bridge.RestartAsync(resource, definition, cancellationToken);
    }

    private bool TryGetDefinition(
        Resource resource,
        out LocalContainerApplicationProcessDefinition definition) =>
        options.Applications.TryGetValue(resource.EffectiveResourceId, out definition!);

    private static IReadOnlyList<ResourceDefinitionDiagnostic> RuntimeUnavailable(Resource resource) =>
    [
        ResourceDefinitionDiagnostic.Error(
            RuntimeUnavailableDiagnosticCode,
            $"No local process runtime mapping is configured for container app resource '{resource.EffectiveResourceId}'.",
            resource.EffectiveResourceId)
    ];
}

public sealed class LocalContainerApplicationProcessRuntimeBridge(
    IHostEnvironment hostEnvironment,
    IConfiguration configuration,
    ILogger<LocalContainerApplicationProcessRuntimeBridge> logger,
    IOptions<ProcessRuntimeSupervisionOptions>? supervisionOptions = null) : IAsyncDisposable
{
    private const string RuntimeFailureDiagnosticCode = "application.container.localProcessRuntimeFailed";
    private const int MaxBufferedLogEntriesPerReplica = 500;
    private readonly ProcessRuntimeSupervisionOptions policy = CapturePolicy(supervisionOptions?.Value);
    private readonly CancellationTokenSource shutdown = new();
    private readonly object disposalLock = new();
    private Task? disposal;

    private readonly HttpClient httpClient = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });
    private readonly ConcurrentDictionary<string, LocalContainerApplicationProcessRuntimeState> states =
        new(StringComparer.OrdinalIgnoreCase);

    public ContainerApplicationRuntimeStatus GetStatus(string resourceId) =>
        states.TryGetValue(resourceId, out var state) ? state.Status : ContainerApplicationRuntimeStatus.Stopped;

    private static ProcessRuntimeSupervisionOptions CapturePolicy(ProcessRuntimeSupervisionOptions? value)
    {
        value ??= new();
        if (value.MaxAutomaticRestarts is < 0 or > 100 || value.RestartDelay < TimeSpan.Zero ||
            value.RestartDelay > TimeSpan.FromHours(1) || value.ShutdownGracePeriod < TimeSpan.Zero ||
            value.ShutdownGracePeriod > TimeSpan.FromMinutes(5))
            throw new ArgumentOutOfRangeException(nameof(value));
        return new() { MaxAutomaticRestarts = value.MaxAutomaticRestarts,
            RestartDelay = value.RestartDelay, ShutdownGracePeriod = value.ShutdownGracePeriod, OwnershipDirectory = value.OwnershipDirectory };
    }

    public IReadOnlyList<LogSource> GetLogSources()
    {
        lock (states)
        {
            return states.Values
                .Where(state => !string.IsNullOrWhiteSpace(state.ResourceId))
                .SelectMany(state => state.Replicas.Select(replica => CreateLogSource(state, replica)))
                .OrderBy(source => source.SourceName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(source => source.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public IReadOnlyList<ResourceManagerResource> GetRuntimeReplicaResources()
    {
        lock (states)
        {
            return states.Values
                .Where(state =>
                    !string.IsNullOrWhiteSpace(state.ResourceId) &&
                    state.ParentResource is not null &&
                    state.Replicas.Count > 0)
                .SelectMany(state => state.Replicas.Select(replica =>
                    CreateRuntimeReplicaResource(state, replica)))
                .OrderBy(resource => resource.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public Task<IReadOnlyList<LogEntry>> ReadLogEntriesAsync(
        string logSourceId,
        int maxEntries = 200,
        DateTimeOffset? before = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReplicaProcess? matchedReplica = null;
        lock (states)
        {
            foreach (var state in states.Values)
            {
                foreach (var replica in state.Replicas)
                {
                    if (string.Equals(
                            CreateLogSourceId(state.ResourceId, replica.Ordinal),
                            logSourceId,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        matchedReplica = replica;
                        break;
                    }
                }

                if (matchedReplica is not null)
                {
                    break;
                }
            }
        }

        if (matchedReplica is null)
        {
            return Task.FromResult<IReadOnlyList<LogEntry>>([]);
        }

        var take = Math.Clamp(maxEntries, 1, 1_000);
        var entries = matchedReplica.LogEntries.ToArray()
            .Where(entry => before is null || entry.Timestamp < before.Value)
            .OrderBy(entry => entry.Timestamp)
            .TakeLast(take)
            .ToArray();
        return Task.FromResult<IReadOnlyList<LogEntry>>(entries);
    }

    public async Task<ResourceProcessMonitoringSnapshot?> GetRuntimeReplicaMonitoringSnapshotAsync(
        string resourceId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
        {
            return null;
        }

        ReplicaProcess? matchedReplica = null;
        lock (states)
        {
            matchedReplica = states.Values
                .SelectMany(state => state.Replicas)
                .FirstOrDefault(replica =>
                    string.Equals(replica.ResourceId, resourceId, StringComparison.OrdinalIgnoreCase));
        }

        if (matchedReplica is null || HasExited(matchedReplica.Process))
        {
            return null;
        }

        try
        {
            var process = matchedReplica.Process;
            var firstTimestamp = DateTimeOffset.UtcNow;
            var firstProcessorTime = process.TotalProcessorTime;
            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);

            process.Refresh();
            if (process.HasExited)
            {
                return null;
            }

            var timestamp = DateTimeOffset.UtcNow;
            var processorTime = process.TotalProcessorTime;
            var elapsed = timestamp - firstTimestamp;
            var cpuPercent = elapsed.TotalMilliseconds > 0
                ? (processorTime - firstProcessorTime).TotalMilliseconds /
                    (elapsed.TotalMilliseconds * Environment.ProcessorCount) * 100
                : 0;

            return new ResourceProcessMonitoringSnapshot(
                process.Id,
                TryGetStartTime(process),
                timestamp,
                Math.Max(0, cpuPercent),
                processorTime,
                process.WorkingSet64,
                process.PrivateMemorySize64,
                process.Threads.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StartAsync(
        Resource resource, LocalContainerApplicationProcessDefinition definition, CancellationToken cancellationToken = default) =>
        ExecuteAsync(resource, definition, "start", cancellationToken);

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> RestartAsync(
        Resource resource, LocalContainerApplicationProcessDefinition definition, CancellationToken cancellationToken = default) =>
        ExecuteAsync(resource, definition, "restart", cancellationToken);

    public ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> StopAsync(
        Resource resource, CancellationToken cancellationToken = default) =>
        ExecuteAsync(resource, null, "stop", cancellationToken);

    private async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> ExecuteAsync(
        Resource resource, LocalContainerApplicationProcessDefinition? definition, string operation, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(shutdown.IsCancellationRequested, this);
        LocalContainerApplicationProcessRuntimeState state;
        lock (states)
        {
            ObjectDisposedException.ThrowIf(shutdown.IsCancellationRequested, this);
            state = states.GetOrAdd(resource.EffectiveResourceId, _ => new());
            state.Observer ??= ObserveAsync(state);
        }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        await state.Gate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            if (policy.OwnershipDirectory is not null && state.Ownership is null)
            {
                if (operation == "start" && (definition!.ReplicaStartTimeout <= TimeSpan.Zero || definition.ReplicaStartTimeout > TimeSpan.FromHours(1)))
                    throw new ArgumentOutOfRangeException(nameof(definition.ReplicaStartTimeout));
                var lease = new DurableProcessOwnership(policy.OwnershipDirectory, resource.EffectiveResourceId, "replica-unit");
                IReadOnlyList<Process> existing;
                try { existing = lease.Reconcile(operation == "start" ? Describe(resource, definition!) : null,
                    operation == "start" ? GetReplicaCount(resource) : null); }
                catch { lease.Dispose(); throw; }
                state.Ownership = lease;
                state.Restarts = lease.RestartCount;
                state.Resource = resource;
                state.Definition = definition is null ? null : CopyDefinition(definition);
                state.ResourceId = resource.EffectiveResourceId;
                state.ResourceName = resource.Name;
                state.ParentResource = ResourceModelResourceManagerMapper.ToResourceManagerResource(resource);
                state.LogFormat = ResolveRuntimeLogFormat(resource);
                var firstPort = definition is null ? 0 : definition.ReplicaPortStart ?? GetIngressPort(resource, definition) + 1;
                lock (states) state.Replicas = existing.Select((process, i) => new ReplicaProcess(i + 1, firstPort + i,
                    process, $"{resource.EffectiveResourceId}:replica-{i + 1}", state.LogFormat, new ConcurrentQueue<LogEntry>())).ToArray();
                if (operation == "start" && existing.Count == GetReplicaCount(resource))
                {
                    state.Status = ContainerApplicationRuntimeStatus.Starting;
                    state.DesiredRunning = true;
                    using var ready = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
                    ready.CancelAfter(definition!.ReplicaStartTimeout);
                    await WaitForReplicasReadyAsync(state, definition, ready.Token).ConfigureAwait(false);
                    state.Proxy = CreateProxy(resource, state, GetIngressPort(resource, definition));
                    await state.Proxy.StartAsync(ready.Token).ConfigureAwait(false);
                    state.ProxyTask = state.Proxy.WaitForShutdownAsync();
                    ready.Token.ThrowIfCancellationRequested();
                    state.Status = ContainerApplicationRuntimeStatus.Running;
                    return [];
                }
            }
            if (operation == "start" && state.Status == ContainerApplicationRuntimeStatus.Running && IsUnitAlive(state)) return [];
            state.DesiredRunning = false;
            state.RetryAt = null;
            state.Restarts = 0;
            state.Ownership?.SetRestartCount(0);
            state.Status = ContainerApplicationRuntimeStatus.Stopping;
            await StopCoreAsync(state, CancellationToken.None).ConfigureAwait(false);
            state.Status = ContainerApplicationRuntimeStatus.Stopped;
            if (operation == "stop") return [];
            state.Resource = resource;
            state.Definition = CopyDefinition(definition!);
            state.DesiredRunning = true;
            await StartCoreAsync(state, linked.Token).ConfigureAwait(false);
            return [];
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            state.DesiredRunning = false;
            await StopCoreAsync(state, CancellationToken.None).ConfigureAwait(false);
            state.Status = ContainerApplicationRuntimeStatus.Stopped;
            throw;
        }
        catch (Exception)
        {
            state.DesiredRunning = false;
            state.Status = ContainerApplicationRuntimeStatus.Failed;
            try { await StopCoreAsync(state, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception) { /* Retain ownership so explicit stop can retry cleanup. */ }
            return [ResourceDefinitionDiagnostic.Error(RuntimeFailureDiagnosticCode,
                "The local process application operation failed. Check runtime output, persistent ownership records, and competing hosts.", resource.EffectiveResourceId)];
        }
        finally { state.Gate.Release(); }
    }

    private async Task StartCoreAsync(LocalContainerApplicationProcessRuntimeState state, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        state.Status = ContainerApplicationRuntimeStatus.Starting;
        var resource = state.Resource!;
        var definition = state.Definition!;
        if (definition.ReplicaStartTimeout <= TimeSpan.Zero || definition.ReplicaStartTimeout > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(definition.ReplicaStartTimeout));
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(token);
        startup.CancelAfter(definition.ReplicaStartTimeout);
        var count = GetReplicaCount(resource);
        var ingressPort = GetIngressPort(resource, definition);
        var firstPort = definition.ReplicaPortStart ?? ingressPort + 1;
        state.ResourceId = resource.EffectiveResourceId;
        state.ResourceName = resource.Name;
        state.ParentResource = ResourceModelResourceManagerMapper.ToResourceManagerResource(resource);
        state.LogFormat = ResolveRuntimeLogFormat(resource);
        state.Ownership?.Prepare(Describe(resource, definition));
        for (var ordinal = 1; ordinal <= count; ordinal++)
        {
            startup.Token.ThrowIfCancellationRequested();
            var replica = StartReplica(definition, ordinal, firstPort + ordinal - 1, resource, state.LogFormat);
            lock (states) state.Replicas = [.. state.Replicas, replica];
            state.Ownership?.Track(replica.Process);
        }
        await WaitForReplicasReadyAsync(state, definition, startup.Token).ConfigureAwait(false);
        state.Proxy = CreateProxy(resource, state, ingressPort);
        await state.Proxy.StartAsync(startup.Token).ConfigureAwait(false);
        // Observe host lifetime independently of the completed start request.
        state.ProxyTask = state.Proxy.WaitForShutdownAsync();
        startup.Token.ThrowIfCancellationRequested();
        state.Ownership?.Commit();
        state.Status = ContainerApplicationRuntimeStatus.Running;
    }

    private static string Describe(Resource resource, LocalContainerApplicationProcessDefinition definition) =>
        $"{GetReplicaCount(resource)}:{GetIngressPort(resource, definition)}:{definition.ReplicaPortStart ?? GetIngressPort(resource, definition) + 1}";

    private static bool IsUnitAlive(LocalContainerApplicationProcessRuntimeState state) =>
        state.Replicas.Count > 0 && state.Replicas.All(replica => !HasExited(replica.Process)) &&
        state.ProxyTask is { IsCompleted: false };

    private async Task ObserveAsync(LocalContainerApplicationProcessRuntimeState state)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
        try
        {
            while (await timer.WaitForNextTickAsync(shutdown.Token).ConfigureAwait(false))
            {
                if (!await state.Gate.WaitAsync(0, shutdown.Token).ConfigureAwait(false)) continue;
                try
                {
                    if (!state.DesiredRunning) continue;
                    if (state.Status == ContainerApplicationRuntimeStatus.Running && !IsUnitAlive(state))
                    {
                        state.Status = ContainerApplicationRuntimeStatus.Failed;
                        await StopCoreAsync(state, CancellationToken.None).ConfigureAwait(false);
                        if (state.Restarts < policy.MaxAutomaticRestarts)
                        {
                            state.RetryAt = DateTimeOffset.UtcNow + policy.RestartDelay;
                            state.Status = ContainerApplicationRuntimeStatus.Starting;
                        }
                        else state.DesiredRunning = false;
                    }
                    if (state.RetryAt is { } retry && retry <= DateTimeOffset.UtcNow)
                    {
                        state.RetryAt = null;
                        state.Restarts++;
                        state.Ownership?.SetRestartCount(state.Restarts);
                        await StartCoreAsync(state, shutdown.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception)
                {
                    state.DesiredRunning = false;
                    state.RetryAt = null;
                    state.Status = ContainerApplicationRuntimeStatus.Failed;
                    try { await StopCoreAsync(state, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception) { /* Preserve ownership on cleanup failure. */ }
                }
                finally { state.Gate.Release(); }
            }
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
    }

    public ValueTask DisposeAsync()
    {
        lock (disposalLock) return new ValueTask(disposal ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        await shutdown.CancelAsync().ConfigureAwait(false);
        LocalContainerApplicationProcessRuntimeState[] snapshot;
        lock (states) snapshot = states.Values.ToArray();
        await Task.WhenAll(snapshot.Select(async state =>
        {
            if (state.Observer is { } observer) await observer.ConfigureAwait(false);
            await state.Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                state.DesiredRunning = false;
                state.RetryAt = null;
                await StopCoreAsync(state, CancellationToken.None).ConfigureAwait(false);
                state.Status = ContainerApplicationRuntimeStatus.Stopped;
            }
            finally { state.Ownership?.Dispose(); state.Gate.Release(); }
        })).ConfigureAwait(false);
        httpClient.Dispose();
    }

    private static LocalContainerApplicationProcessDefinition CopyDefinition(LocalContainerApplicationProcessDefinition definition)
    {
        var copy = new LocalContainerApplicationProcessDefinition
        {
            ProjectPath = definition.ProjectPath, WorkingDirectory = definition.WorkingDirectory,
            DotNetExecutable = definition.DotNetExecutable, HealthPath = definition.HealthPath,
            IngressPort = definition.IngressPort, ReplicaPortStart = definition.ReplicaPortStart,
            ReplicaServiceNamePrefix = definition.ReplicaServiceNamePrefix, TraceIngestEndpoint = definition.TraceIngestEndpoint,
            MetricIngestEndpoint = definition.MetricIngestEndpoint, ReplicaStartTimeout = definition.ReplicaStartTimeout
        };
        foreach (var item in definition.Environment) copy.Environment[item.Key] = item.Value;
        return copy;
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    private WebApplication CreateProxy(
        Resource resource,
        LocalContainerApplicationProcessRuntimeState state,
        int ingressPort)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            EnvironmentName = hostEnvironment.EnvironmentName,
            ContentRootPath = hostEnvironment.ContentRootPath
        });
        builder.WebHost.UseUrls($"http://localhost:{ingressPort.ToString(CultureInfo.InvariantCulture)}");
        var app = builder.Build();
        app.UseWebSockets();
        app.Run(context => ProxyAsync(context, resource, state));
        return app;
    }

    private async Task ProxyAsync(
        HttpContext context,
        Resource resource,
        LocalContainerApplicationProcessRuntimeState state)
    {
        var replica = SelectReplica(context, resource, state);
        if (replica is null) { context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable; return; }
        try
        {
            if (context.WebSockets.IsWebSocketRequest)
            {
                await ProxyWebSocketAsync(context, replica);
                return;
            }

            using var request = CreateProxyRequest(context, replica);
            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                context.RequestAborted);
            context.Response.StatusCode = (int)response.StatusCode;
            CopyResponseHeaders(response, context.Response);
            AppendAffinityCookie(context, resource, replica);

            if (IsSignalRNegotiateRequest(context))
            {
                var payload = await response.Content.ReadAsByteArrayAsync(context.RequestAborted);
                TrackSignalRConnection(state, payload, replica);
                await context.Response.Body.WriteAsync(payload, context.RequestAborted);
            }
            else
            {
                await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
            }
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            logger.LogError(
                "Local process container app proxy forwarding failed for {ResourceId}, replica {ReplicaOrdinal} on port {ReplicaPort}.",
                resource.EffectiveResourceId,
                replica.Ordinal,
                replica.Port);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "local_container_app_proxy_failed",
                    message = "The replica could not complete the request.",
                    replica = replica.Ordinal,
                    replicaPort = replica.Port
                });
            }
        }
    }

    private static ReplicaProcess? SelectReplica(
        HttpContext context,
        Resource resource,
        LocalContainerApplicationProcessRuntimeState state)
    {
        var replicas = state.Replicas;
        if (state.Status != ContainerApplicationRuntimeStatus.Running || replicas.Count == 0) return null;
        if (TryGetSignalRConnectionId(context, out var connectionId) &&
            state.SignalRConnections.TryGetValue(connectionId, out var connectionReplica) &&
            replicas.Any(replica => replica.Ordinal == connectionReplica.Ordinal))
        {
            return connectionReplica;
        }

        var cookieName = GetAffinityCookieName(resource);
        if (!string.IsNullOrWhiteSpace(cookieName) &&
            context.Request.Cookies.TryGetValue(cookieName, out var cookieValue) &&
            int.TryParse(cookieValue, CultureInfo.InvariantCulture, out var ordinal) &&
            replicas.FirstOrDefault(replica => replica.Ordinal == ordinal) is { } matched)
        {
            return matched;
        }

        var index = Interlocked.Increment(ref state.NextReplicaIndex) - 1;
        return replicas[(int)((uint)index % (uint)replicas.Count)];
    }

    private static bool IsSignalRNegotiateRequest(HttpContext context) =>
        HttpMethods.IsPost(context.Request.Method) &&
        context.Request.Path.Value?.EndsWith("/negotiate", StringComparison.OrdinalIgnoreCase) == true;

    private void TrackSignalRConnection(
        LocalContainerApplicationProcessRuntimeState state,
        byte[] payload,
        ReplicaProcess replica)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            if (document.RootElement.TryGetProperty("connectionToken", out var connectionToken) &&
                !string.IsNullOrWhiteSpace(connectionToken.GetString()))
            {
                state.SignalRConnections[connectionToken.GetString()!] = replica;
            }

            if (document.RootElement.TryGetProperty("connectionId", out var connectionId) &&
                !string.IsNullOrWhiteSpace(connectionId.GetString()))
            {
                state.SignalRConnections[connectionId.GetString()!] = replica;
            }
        }
        catch (JsonException exception)
        {
            logger.LogWarning(
                exception,
                "Local process container app proxy could not read negotiate response for replica {ReplicaOrdinal}.",
                replica.Ordinal);
        }
    }

    private static bool TryGetSignalRConnectionId(
        HttpContext context,
        out string connectionId)
    {
        connectionId = string.Empty;
        if (!context.Request.Query.TryGetValue("id", out var values))
        {
            return false;
        }

        connectionId = values.FirstOrDefault() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(connectionId);
    }

    private static void AppendAffinityCookie(
        HttpContext context,
        Resource resource,
        ReplicaProcess replica)
    {
        var cookieName = GetAffinityCookieName(resource);
        if (string.IsNullOrWhiteSpace(cookieName))
        {
            return;
        }

        var maxAge = GetAffinityDuration(resource);
        context.Response.Cookies.Append(
            cookieName,
            replica.Ordinal.ToString(CultureInfo.InvariantCulture),
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                MaxAge = maxAge
            });
    }

    private static HttpRequestMessage CreateProxyRequest(HttpContext context, ReplicaProcess replica)
    {
        var targetUri = new UriBuilder(
            Uri.UriSchemeHttp,
            IPAddress.Loopback.ToString(),
            replica.Port,
            context.Request.Path)
        {
            Query = context.Request.QueryString.HasValue
                ? context.Request.QueryString.Value
                : null
        }.Uri;

        var request = new HttpRequestMessage(
            new HttpMethod(context.Request.Method),
            targetUri);

        if (HttpMethods.IsPost(context.Request.Method) ||
            HttpMethods.IsPut(context.Request.Method) ||
            HttpMethods.IsPatch(context.Request.Method))
        {
            request.Content = new StreamContent(context.Request.Body);
        }

        foreach (var header in context.Request.Headers)
        {
            if (string.Equals(header.Key, "Host", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
            {
                request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
        }

        return request;
    }

    private static void CopyResponseHeaders(HttpResponseMessage source, HttpResponse target)
    {
        foreach (var header in source.Headers)
        {
            target.Headers[header.Key] = header.Value.ToArray();
        }

        foreach (var header in source.Content.Headers)
        {
            target.Headers[header.Key] = header.Value.ToArray();
        }

        target.Headers.Remove("transfer-encoding");
    }

    private async Task ProxyWebSocketAsync(HttpContext context, ReplicaProcess replica)
    {
        using var clientSocket = await context.WebSockets.AcceptWebSocketAsync();
        using var backendSocket = new ClientWebSocket();
        foreach (var protocol in context.WebSockets.WebSocketRequestedProtocols)
        {
            backendSocket.Options.AddSubProtocol(protocol);
        }

        var targetUri = new UriBuilder(
            Uri.UriSchemeWs,
            IPAddress.Loopback.ToString(),
            replica.Port,
            context.Request.Path)
        {
            Query = context.Request.QueryString.HasValue
                ? context.Request.QueryString.Value
                : null
        }.Uri;

        try
        {
            await backendSocket.ConnectAsync(targetUri, context.RequestAborted);
            await Task.WhenAny(
                RelayWebSocketAsync(clientSocket, backendSocket, context.RequestAborted),
                RelayWebSocketAsync(backendSocket, clientSocket, context.RequestAborted));
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Local process container app WebSocket proxy failed for {Path}{QueryString} to replica {ReplicaOrdinal} on port {ReplicaPort}.",
                context.Request.Path,
                context.Request.QueryString,
                replica.Ordinal,
                replica.Port);
            throw;
        }
    }

    private static async Task RelayWebSocketAsync(
        WebSocket source,
        WebSocket target,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (!cancellationToken.IsCancellationRequested &&
            source.State == WebSocketState.Open &&
            target.State == WebSocketState.Open)
        {
            var result = await source.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                await target.CloseOutputAsync(
                    result.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                    result.CloseStatusDescription,
                    cancellationToken);
                return;
            }

            await target.SendAsync(
                buffer.AsMemory(0, result.Count),
                result.MessageType,
                result.EndOfMessage,
                cancellationToken);
        }
    }

    private ReplicaProcess StartReplica(
        LocalContainerApplicationProcessDefinition definition,
        int replicaOrdinal,
        int port,
        Resource resource,
        LogFormat logFormat)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = definition.DotNetExecutable,
            WorkingDirectory = definition.WorkingDirectory ?? hostEnvironment.ContentRootPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--no-build");
        startInfo.ArgumentList.Add("--project");
        startInfo.ArgumentList.Add(definition.ProjectPath);
        startInfo.ArgumentList.Add("--no-launch-profile");
        startInfo.Environment["ASPNETCORE_URLS"] = $"http://localhost:{port.ToString(CultureInfo.InvariantCulture)}";
        startInfo.Environment["CLOUDSHELL_REPLICA_ORDINAL"] = replicaOrdinal.ToString(CultureInfo.InvariantCulture);
        var replicaResourceId =
            $"{resource.EffectiveResourceId}:replica-{replicaOrdinal.ToString(CultureInfo.InvariantCulture)}";
        var replicaCount = GetReplicaCount(resource);
        startInfo.Environment["CLOUDSHELL_RESOURCE_ID"] = replicaResourceId;
        startInfo.Environment["CLOUDSHELL_TELEMETRY_RESOURCE_ID"] = resource.EffectiveResourceId;
        startInfo.Environment["OTEL_SERVICE_NAME"] =
            $"{definition.ReplicaServiceNamePrefix}{replicaOrdinal.ToString(CultureInfo.InvariantCulture)}";
        startInfo.Environment["OTEL_RESOURCE_ATTRIBUTES"] =
            CreateOtelResourceAttributes(resource, replicaResourceId, replicaOrdinal, replicaCount);
        AddEnvironment(
            startInfo,
            "CLOUDSHELL_TRACE_INGEST_ENDPOINT",
            FirstNonEmpty(definition.TraceIngestEndpoint, configuration["Observability:TraceIngestEndpoint"]));
        AddEnvironment(
            startInfo,
            "CLOUDSHELL_METRIC_INGEST_ENDPOINT",
            FirstNonEmpty(definition.MetricIngestEndpoint, configuration["Observability:MetricIngestEndpoint"]));
        foreach (var item in definition.Environment)
        {
            startInfo.Environment[item.Key] = item.Value;
        }

        var process = Process.Start(startInfo) ??
            throw new InvalidOperationException(
                $"Failed to start the local process replica for '{GetResourceLabel(resource)}'.");
        var replica = new ReplicaProcess(
            replicaOrdinal,
            port,
            process,
            replicaResourceId,
            logFormat,
            new ConcurrentQueue<LogEntry>());
        _ = DrainOutputSafelyAsync(resource, process.StandardOutput, replica, isError: false);
        _ = DrainOutputSafelyAsync(resource, process.StandardError, replica, isError: true);
        return replica;
    }

    private async Task WaitForReplicasReadyAsync(
        LocalContainerApplicationProcessRuntimeState state,
        LocalContainerApplicationProcessDefinition definition,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow.Add(definition.ReplicaStartTimeout);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var readyCount = 0;
            foreach (var replica in state.Replicas)
            {
                if (HasExited(replica.Process))
                {
                    throw new InvalidOperationException(
                        $"Local process replica {replica.Ordinal.ToString(CultureInfo.InvariantCulture)} exited before it became ready.");
                }

                try
                {
                    using var response = await httpClient.GetAsync(
                        $"http://127.0.0.1:{replica.Port.ToString(CultureInfo.InvariantCulture)}{NormalizePath(definition.HealthPath)}",
                        cancellationToken);
                    if (response.IsSuccessStatusCode)
                    {
                        readyCount++;
                    }
                }
                catch (HttpRequestException)
                {
                }
            }

            if (readyCount == state.Replicas.Count)
            {
                return;
            }

            await Task.Delay(250, cancellationToken);
        }

        throw new TimeoutException(
            $"Local process container app replicas did not become ready within {definition.ReplicaStartTimeout.TotalSeconds.ToString(CultureInfo.InvariantCulture)} seconds.");
    }

    private async Task StopCoreAsync(LocalContainerApplicationProcessRuntimeState state, CancellationToken cancellationToken)
    {
        Exception? failure = null;
        if (state.Proxy is { } proxy)
        {
            try
            {
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await proxy.StopAsync(stop.Token).ConfigureAwait(false);
                if (state.ProxyTask is { } task)
                {
                    try { await task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); }
                    catch (Exception) when (task.IsCompleted)
                    {
                        // A completed proxy failure is the recovery trigger, not a cleanup failure.
                    }
                }
                await proxy.DisposeAsync().ConfigureAwait(false);
                state.Proxy = null;
                state.ProxyTask = null;
            }
            catch (Exception exception) { failure = exception; }
        }
        await Task.WhenAll(state.Replicas.Select(async replica =>
        {
            try
            {
                await ProcessRuntimeSupervision.StopProcessAsync(replica.Process, policy.ShutdownGracePeriod).ConfigureAwait(false);
                lock (states)
                {
                    state.Replicas = state.Replicas.Where(item => item != replica).ToArray();
                    replica.Process.Dispose();
                }
            }
            catch (Exception exception) { Interlocked.CompareExchange(ref failure, exception, null); }
        })).ConfigureAwait(false);
        state.SignalRConnections.Clear();
        state.NextReplicaIndex = 0;
        if (failure is not null) throw new InvalidOperationException("Owned runtime cleanup did not complete.", failure);
        state.Ownership?.Clear();
    }

    private static LogSource CreateLogSource(
        LocalContainerApplicationProcessRuntimeState state,
        ReplicaProcess replica)
    {
        var sourceName = string.IsNullOrWhiteSpace(state.ResourceName)
            ? state.ResourceId
            : state.ResourceName;
        return new LogSource(
            CreateLogSourceId(state.ResourceId, replica.Ordinal),
            $"Replica {replica.Ordinal.ToString(CultureInfo.InvariantCulture)} logs",
            "Container app local process runtime",
            sourceName,
            LogSourceKind.Resource,
            Kind: ResourceLogSourceKind.ProcessOutput,
            Format: replica.LogFormat,
            Storage: LogStorage.InMemory,
            Capabilities: LogSourceCapabilities.Read,
            ResourceId: state.ResourceId,
            ProducerResourceId: replica.ResourceId,
            Description: "Runtime replica process output.",
            Origin: ResourceLogSourceOrigin.ProviderProjected,
            Purpose: ResourceLogSourcePurpose.Default,
            Availability: HasExited(replica.Process)
                ? LogSourceAvailability.Persisted
                : LogSourceAvailability.ProducerRunning);
    }

    private static ResourceManagerResource CreateRuntimeReplicaResource(
        LocalContainerApplicationProcessRuntimeState state,
        ReplicaProcess replica)
    {
        var parent = state.ParentResource ??
            throw new InvalidOperationException("Local process replica resources require a parent resource.");
        var replicaOrdinal = replica.Ordinal.ToString(CultureInfo.InvariantCulture);
        var totalReplicas = state.Replicas.Count.ToString(CultureInfo.InvariantCulture);
        var replicaName = $"Replica {replicaOrdinal}";
        var endpoint = ResolveReplicaEndpoint(parent);
        var protocol = NormalizeProtocol(endpoint?.Protocol);
        var endpointName = endpoint?.Name ?? "http";
        var resourceId = replica.ResourceId;
        var deploymentServiceId = ResourceOrchestratorReplicaGroups.CreateDefaultServiceName(parent.Id);
        var runtimeRevisionId = ResolveRuntimeRevisionId(parent);
        var replicaGroupId = ResourceOrchestratorReplicaGroups.CreateReplicaGroupId(
            deploymentServiceId,
            runtimeRevisionId);

        return new ResourceManagerResource(
            resourceId,
            $"{parent.EffectiveDisplayName} replica {replicaOrdinal}",
            "runtime.container",
            "Container app local process runtime",
            parent.Region,
            HasExited(replica.Process) ? ResourceManagerState.Stopped : ResourceManagerState.Running,
            [ResourceEndpoint.Contract(endpointName, protocol, ResourceExposureScope.Local, replica.Port)],
            parent.Version,
            DateTimeOffset.UtcNow,
            [],
            ParentResourceId: parent.Id,
            TypeId: "runtime.container",
            HealthChecks: parent.ResourceHealthChecks,
            ResourceClass: ResourceManagerClass.Container,
            Attributes: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [ResourceAttributeNames.DeploymentServiceId] = deploymentServiceId,
                [ResourceAttributeNames.DeploymentReplicaGroupId] = replicaGroupId,
                [ResourceAttributeNames.RuntimeKind] = "containerReplica",
                [ResourceAttributeNames.RuntimeReplicaOrdinal] = replicaOrdinal,
                [ResourceAttributeNames.RuntimeReplicaCount] = totalReplicas,
                [ResourceAttributeNames.RuntimeRevision] = runtimeRevisionId,
                [ResourceAttributeNames.RuntimeMaterialization] = "localProcess"
            },
            Capabilities:
            [
                new(ResourceCapabilityIds.LogSources),
                new(ResourceCapabilityIds.Monitoring)
            ],
            EndpointNetworkMappings:
            [
                ResourceEndpointNetworkMapping.ForEndpoint(
                    resourceId,
                    endpointName,
                    $"{protocol}://localhost:{replica.Port.ToString(CultureInfo.InvariantCulture)}",
                    ResourceExposureScope.Local,
                    sourceEndpointName: endpointName)
            ],
            Source: ResourceSource.Orchestrator,
            ManagementMode: ResourceManagementMode.RuntimeManaged,
            Visibility: ResourceVisibility.Hidden,
            OwnerResourceId: parent.Id,
            CleanupBehavior: ResourceCleanupBehavior.DeleteWithOwner,
            Observability: CreateRuntimeReplicaObservability(
                parent.Id,
                resourceId,
                replicaName,
                replicaOrdinal,
                totalReplicas,
                runtimeRevisionId));
    }

    private static string ResolveRuntimeRevisionId(ResourceManagerResource resource)
    {
        var image = resource.ResourceAttributes.GetValueOrDefault(ResourceAttributeNames.ContainerImage);
        if (string.IsNullOrWhiteSpace(image))
        {
            return resource.Version;
        }

        return ContainerApplicationRuntimeRevisions.CreateImageRevisionId(
            resource.ResourceAttributes.GetValueOrDefault(ResourceAttributeNames.ContainerRegistry),
            image);
    }

    private static string ResolveRuntimeRevisionId(Resource resource)
    {
        var image = resource.Attributes.GetString(ContainerApplicationResourceTypeProvider.Attributes.ContainerImage);
        if (string.IsNullOrWhiteSpace(image))
        {
            return string.IsNullOrWhiteSpace(resource.Version) ? "revision" : resource.Version;
        }

        return ContainerApplicationRuntimeRevisions.CreateImageRevisionId(
            resource.Attributes.GetString(ContainerApplicationResourceTypeProvider.Attributes.ContainerRegistry),
            image);
    }

    private static ResourceEndpoint? ResolveReplicaEndpoint(ResourceManagerResource parent) =>
        parent.Endpoints.FirstOrDefault(endpoint =>
            string.Equals(endpoint.Name, "http", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(endpoint.Protocol, "http", StringComparison.OrdinalIgnoreCase)) ??
        parent.Endpoints.FirstOrDefault();

    private static ResourceObservability CreateRuntimeReplicaObservability(
        string parentResourceId,
        string replicaResourceId,
        string replicaName,
        string replicaOrdinal,
        string replicaCount,
        string runtimeRevisionId) =>
        new(
            Logs: true,
            Traces: true,
            Metrics: true,
            ResourceAttributes: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["cloudshell.resource.id"] = replicaResourceId,
                ["cloudshell.resource.type"] = "runtime.container",
                [TelemetryAttributeNames.ScopeResourceId] = parentResourceId,
                [TelemetryAttributeNames.ScopeName] = replicaName,
                [TelemetryAttributeNames.ScopeKind] = "runtime",
                [TelemetryAttributeNames.RuntimeReplicaOrdinal] = replicaOrdinal,
                [TelemetryAttributeNames.RuntimeReplicaCount] = replicaCount,
                [TelemetryAttributeNames.DeploymentRevision] = runtimeRevisionId
            },
            Scopes:
            [
                new(
                    parentResourceId,
                    replicaName,
                    "runtime",
                    $"Runtime replica {replicaOrdinal}",
                    DeploymentRevision: runtimeRevisionId,
                    Attributes: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        [TelemetryAttributeNames.RuntimeReplicaOrdinal] = replicaOrdinal,
                        [TelemetryAttributeNames.RuntimeReplicaCount] = replicaCount,
                        [TelemetryAttributeNames.DeploymentRevision] = runtimeRevisionId
                    })
            ]);

    private static string CreateLogSourceId(
        string resourceId,
        int replicaOrdinal) =>
        $"{resourceId}:replica-{replicaOrdinal.ToString(CultureInfo.InvariantCulture)}:logs";

    private static LogFormat ResolveRuntimeLogFormat(Resource resource)
    {
        var definitions = resource.Capabilities.Get<ResourceLogSourceDefinitionSet>(
            ResourceLogSourceCapabilityIds.LogSources);
        var consoleDefinition = definitions?.Sources?
            .FirstOrDefault(source =>
                string.Equals(
                    source.Kind,
                    ResourceLogSourceDefinitionValues.ProcessOutput,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    source.Purpose,
                    ResourceLogSourceDefinitionValues.Default,
                    StringComparison.OrdinalIgnoreCase));

        return Enum.TryParse<LogFormat>(
            consoleDefinition?.Format,
            ignoreCase: true,
            out var format)
                ? format
                : LogFormat.PlainText;
    }

    private static int GetReplicaCount(Resource resource)
    {
        var rawReplicas = resource.Attributes.GetString(
            ContainerApplicationResourceTypeProvider.Attributes.ContainerReplicas);
        return int.TryParse(rawReplicas, CultureInfo.InvariantCulture, out var replicas)
            ? Math.Max(1, replicas)
            : 1;
    }

    private static string NormalizeProtocol(string? protocol) =>
        string.IsNullOrWhiteSpace(protocol) ? "http" : protocol.Trim().ToLowerInvariant();

    private static string CreateOtelResourceAttributes(
        Resource resource,
        string replicaResourceId,
        int replica,
        int replicaCount)
    {
        var replicaOrdinal = replica.ToString(CultureInfo.InvariantCulture);
        var totalReplicas = replicaCount.ToString(CultureInfo.InvariantCulture);
        var runtimeRevisionId = ResolveRuntimeRevisionId(resource);
        return string.Join(
            ',',
            CreateOtelAttribute("service.instance.id", replicaResourceId),
            CreateOtelAttribute("cloudshell.resource.id", replicaResourceId),
            CreateOtelAttribute("cloudshell.resource.type", "runtime.process"),
            CreateOtelAttribute(TelemetryAttributeNames.ScopeResourceId, resource.EffectiveResourceId),
            CreateOtelAttribute(TelemetryAttributeNames.ScopeName, $"Replica {replicaOrdinal}"),
            CreateOtelAttribute(TelemetryAttributeNames.ScopeKind, "runtime"),
            CreateOtelAttribute(TelemetryAttributeNames.RuntimeReplicaOrdinal, replicaOrdinal),
            CreateOtelAttribute(TelemetryAttributeNames.RuntimeReplicaCount, totalReplicas),
            CreateOtelAttribute(TelemetryAttributeNames.DeploymentRevision, runtimeRevisionId));
    }

    private static string CreateOtelAttribute(
        string name,
        string value) =>
        $"{name}={EscapeOtelAttributeValue(value)}";

    private static string EscapeOtelAttributeValue(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var current in value)
        {
            if (current is '\\' or ',' or '=')
            {
                builder.Append('\\');
            }

            builder.Append(current);
        }

        return builder.ToString();
    }

    private static void AddEnvironment(
        ProcessStartInfo startInfo,
        string name,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        startInfo.Environment[name] = value;
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    private static int GetIngressPort(
        Resource resource,
        LocalContainerApplicationProcessDefinition definition)
    {
        if (definition.IngressPort is { } configuredPort)
        {
            return configuredPort;
        }

        var request = resource.Attributes
            .GetObject<NetworkingEndpointRequestValue[]>(
                ContainerApplicationResourceTypeProvider.Attributes.EndpointRequests)?
            .FirstOrDefault(request => request.Port is > 0);
        if (request?.Port is { } mappedPort)
        {
            return mappedPort;
        }

        return 5095;
    }

    private static string? GetAffinityCookieName(Resource resource)
    {
        var mode = resource.Attributes.GetString(
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityMode);
        if (!string.Equals(mode, "Cookie", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return resource.Attributes.GetString(
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityCookieName);
    }

    private static TimeSpan? GetAffinityDuration(Resource resource)
    {
        var rawSeconds = resource.Attributes.GetString(
            ContainerApplicationResourceTypeProvider.Attributes.RoutingSessionAffinityDurationSeconds);
        return int.TryParse(rawSeconds, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }

    private async Task DrainOutputSafelyAsync(Resource resource, StreamReader reader, ReplicaProcess replica, bool isError)
    {
        try { await DrainOutputAsync(resource, reader, replica, isError).ConfigureAwait(false); }
        catch (Exception exception) when (exception is ObjectDisposedException or IOException) { }
    }

    private async Task DrainOutputAsync(
        Resource resource,
        StreamReader reader,
        ReplicaProcess replica,
        bool isError)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            var source = isError ? "stderr" : "stdout";
            replica.LogEntries.Enqueue(ContainerApplicationRuntimeLogParser.ParseProcessOutputLine(
                line,
                source,
                isError ? "Error" : "Information",
                replica.LogFormat,
                DateTimeOffset.UtcNow));
            while (replica.LogEntries.Count > MaxBufferedLogEntriesPerReplica &&
                replica.LogEntries.TryDequeue(out _))
            {
            }

            if (isError)
            {
                logger.LogWarning(
                    "{ResourceLabel} replica {Replica}: {Line}",
                    GetResourceLabel(resource),
                    replica.Ordinal,
                    line);
            }
            else
            {
                logger.LogInformation(
                    "{ResourceLabel} replica {Replica}: {Line}",
                    GetResourceLabel(resource),
                    replica.Ordinal,
                    line);
            }
        }
    }

    private static string NormalizePath(string path) =>
        path.StartsWith('/', StringComparison.Ordinal)
            ? path
            : "/" + path;

    private static string GetResourceLabel(Resource resource) =>
        string.IsNullOrWhiteSpace(resource.State.DisplayName)
            ? resource.EffectiveResourceId
            : resource.State.DisplayName;

    private static DateTimeOffset? TryGetStartTime(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private sealed record ReplicaProcess(
        int Ordinal,
        int Port,
        Process Process,
        string ResourceId,
        LogFormat LogFormat,
        ConcurrentQueue<LogEntry> LogEntries);

    private sealed class LocalContainerApplicationProcessRuntimeState
    {
        public string ResourceId { get; set; } = string.Empty;

        public string ResourceName { get; set; } = string.Empty;

        public ResourceManagerResource? ParentResource { get; set; }

        public LogFormat LogFormat { get; set; } = LogFormat.PlainText;

        public volatile IReadOnlyList<ReplicaProcess> Replicas = [];

        public readonly SemaphoreSlim Gate = new(1, 1);
        public volatile ContainerApplicationRuntimeStatus Status = ContainerApplicationRuntimeStatus.Stopped;
        public bool DesiredRunning;
        public int Restarts;
        public DateTimeOffset? RetryAt;
        public Resource? Resource;
        public LocalContainerApplicationProcessDefinition? Definition;
        public Task? Observer;
        public DurableProcessOwnership? Ownership;

        public ConcurrentDictionary<string, ReplicaProcess> SignalRConnections { get; } =
            new(StringComparer.Ordinal);

        public WebApplication? Proxy { get; set; }

        public Task? ProxyTask { get; set; }

        public int NextReplicaIndex;
    }
}

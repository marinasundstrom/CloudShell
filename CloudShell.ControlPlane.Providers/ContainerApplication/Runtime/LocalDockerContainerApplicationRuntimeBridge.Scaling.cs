using CloudShell.Abstractions.ResourceManager;
using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using CloudShell.ControlPlane.ResourceModel;

namespace CloudShell.ControlPlane.Providers;

public sealed partial class LocalDockerContainerApplicationRuntimeBridge
{
    private readonly ConcurrentDictionary<string, ContainerDemandScaler> scalers = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim scalingGate = new(1, 1);

    private readonly ContainerScalingActivationStore activations = new(configuration, hostEnvironment, environmentScope, options.Value.NameScope, resourceStorage);

    public async Task<bool> RearmScalingAsync(CancellationToken token)
    {
        bool complete = true;
        foreach (var path in activations.Files())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var id = ContainerScalingActivationStore.Read(path).ResourceId;
                if (scalers.ContainsKey(id)) continue;
                using var scope = CreateDemandScope();
                var resolver = scope.ServiceProvider.GetRequiredService<ResourceModelGraphResourceResolver>();
                var resolved = await resolver.ResolveAsync(id, cancellationToken: token);
                if (resolved.Target is not { } resource || resolved.HasErrors)
                    throw new InvalidOperationException($"Scaling activation is waiting for resource '{id}'.");
                if (resource.Type.TypeId != ContainerApplicationResourceTypeProvider.ResourceTypeId || ScalingRules(resource) is not { } rules)
                {
                    await StopScalerAsync(resource);
                    continue;
                }

                var definition = await ResolveContainerNamesAsync(resource, ResolveDefinition(resource), token);
                await StartScalerAsync(resource, definition, rules, token, recovering: true);
            }
            catch (FileNotFoundException) when (!File.Exists(path)) { } // Explicitly stopped during recovery.
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                logger?.LogWarning(ex, "Unable to rearm container scaling from {Activation}; recovery will retry.", path);
                complete = false;
            }
        }
        return complete;
    }

    public int? GetDemandReplicaCount(Resource resource) => ScalingRules(resource) is null ? null :
        scalers.TryGetValue(resource.EffectiveResourceId, out var scaler) ? scaler.WorkerCount : 0;

    private static ContainerScalingRules? ScalingRules(Resource resource) =>
        ContainerScalingRules.Read(id => resource.Attributes.GetString(id));

    private async Task StartScalerAsync(Resource resource, LocalDockerContainerApplicationRuntimeDefinition definition,
        ContainerScalingRules rules, CancellationToken token, bool recovering = false)
    {
        if (rules.ValidationError is { } error) throw new InvalidOperationException(error);
        bool http = TryResolveHttpEndpoint(resource, [], out var endpoint);
        if (!http && rules.RequestsPerReplica > 0)
            throw new InvalidOperationException("Request scaling requires an HTTP endpoint with a published port.");
        if (GetConnectivity(resource) != ContainerHostConnectivity.Local)
            throw new InvalidOperationException("Demand scaling requires a local Docker host.");
        if (CreateSessionAffinityPolicyFromResource(resource) is not null)
            throw new InvalidOperationException("Demand scaling requires session affinity to be disabled.");
        var port = endpoint?.Port;
        Uri Backend(int ordinal) => new UriBuilder("http", "127.0.0.1",
            LocalDockerContainerApplicationRuntimeConventions.ResolveReplicaProbePort(definition, configuration, ordinal, port!.Value)).Uri;
        if (http) _ = Backend(rules.MaxReplicas);

        if (rules.MessagesPerReplica > 0)
        {
            using var scope = CreateDemandScope();
            ResolveDemandProvider(scope, rules.SourceResourceId);
        }

        await scalingGate.WaitAsync(token);
        try
        {
            if (recovering && (scalers.ContainsKey(resource.EffectiveResourceId) || !activations.IsArmed(resource.EffectiveResourceId))) return;
            var revision = LocalDockerContainerApplicationRuntimeConventions.ResolveRuntimeRevisionId(resource);
            if (scalers.TryGetValue(resource.EffectiveResourceId, out var existing))
            {
                if (existing.RevisionId == revision)
                {
                    if (existing.Rules != rules) existing.UpdateRules(rules);
                    return;
                }
                await existing.DisposeAsync();
                scalers.TryRemove(resource.EffectiveResourceId, out _);
            }
            var image = ResolveImage(resource);
            var runner = commandRunner.ForResource(definition.ResourceId);
            async Task<bool> ImageAvailableAsync() =>
                (await runner.RunAsync("docker", ["image", "inspect", "--format", "{{.Id}}", image], token, throwOnError: false)).ExitCode == 0;
            if (!recovering || !await ImageAvailableAsync())
            {
                await PublishImageAsync(definition, resource, image, token);
                if (!await ImageAvailableAsync()) await runner.RunAsync("docker", ["pull", image], token);
            }
            await EnsureContainerNetworkAsync(definition, token);
            await RemoveIngressAsync(definition, token);
            // A previous host may have exited before releasing its workers.
            var owned = await runner.RunAsync("docker", ["ps", "-a", "--format", "{{.Names}}", "--filter",
                $"label={ContainerHostRuntimeLabels.OwnerResourceId}={resource.EffectiveResourceId}",
                "--filter",
                $"label={ContainerHostRuntimeLabels.Role}=replica"], token);
            var ids = owned.Output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Where(name => name.StartsWith(definition.ReplicaContainerNamePrefix, StringComparison.Ordinal) &&
                    int.TryParse(name.AsSpan(definition.ReplicaContainerNamePrefix.Length), out var ordinal) &&
                    name == LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, ordinal))
                .ToArray();
            if (ids.Length > 0) await runner.RunAsync("docker", ["rm", "-f", .. ids], token);

            var suspended = new HashSet<int>();
            async Task Start(int ordinal, CancellationToken ct)
            {
                bool resumed = false;
                if (suspended.Remove(ordinal))
                {
                    var name = LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, ordinal);
                    var result = await runner.RunAsync("docker", ["start", name], ct, throwOnError: false);
                    resumed = result.ExitCode == 0;
                    if (!resumed) await RemoveReplicaAsync(definition, ordinal, ct);
                }
                if (!resumed) await StartReplicaAsync(definition, resource, image, ordinal, ct, replaceExisting: false);
                if (!http) return;
                try
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(TimeSpan.FromSeconds(45));
                    var target = Backend(ordinal);
                    var declared = resource.Capabilities.Get<ResourceHealthCheckDefinitionSet>(ResourceHealthCheckCapabilityIds.HealthChecks);
                    var checks = DockerIngressReadiness.SelectChecks(declared?.Checks ?? [], endpoint!.Name);
                    using var probe = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
                    // Docker can accept TCP before the application can answer HTTP on its published port.
                    if (checks.Count == 0)
                    {
                        while (true)
                        {
                            using var request = new HttpRequestMessage(HttpMethod.Head, target);
                            try
                            {
                                using var response = await probe.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
                                break;
                            }
                            catch (HttpRequestException) { await Task.Delay(100, deadline.Token); }
                        }
                    }
                    await DockerIngressReadiness.WaitAsync(probe, target, checks, TimeSpan.FromSeconds(30), deadline.Token);
                }
                catch
                {
                    await RemoveReplicaAsync(definition, ordinal, CancellationToken.None);
                    throw;
                }
            }

            var scaler = new ContainerDemandScaler(rules, port, Backend, Start,
                async (ordinal, ct) =>
                {
                    var name = LocalDockerContainerApplicationRuntimeConventions.CreateReplicaContainerName(definition, ordinal);
                    await runner.RunAsync("docker", ["stop", name], ct);
                    suspended.Add(ordinal);
                },
                ReadQueueAsync, logger ?? NullLogger<LocalDockerContainerApplicationRuntimeBridge>.Instance,
                (ordinal, ct) => RemoveReplicaAsync(definition, ordinal, ct)) { RevisionId = revision };
            try
            {
                await scaler.StartAsync(token);
                activations.Arm(resource.EffectiveResourceId, revision);
            }
            catch { await scaler.DisposeAsync(); throw; }
            scalers[resource.EffectiveResourceId] = scaler;
        }
        finally { scalingGate.Release(); }
    }

    private async Task<(long, long)?> ReadQueueAsync(ContainerScalingRules rules, CancellationToken token)
    {
        using var scope = CreateDemandScope();
        var (source, provider) = ResolveDemandProvider(scope, rules.SourceResourceId);
        var sample = await provider.ReadAsync(source, rules.SourceSelector, token);
        return sample is { Pending: >= 0, InProgress: >= 0 } ? (sample.Pending, sample.InProgress) : null;
    }

    private IServiceScope CreateDemandScope() => scopeFactory?.CreateScope() ??
        throw new InvalidOperationException("Message scaling requires a Control Plane demand provider.");

    private static (CloudShell.Abstractions.ResourceManager.Resource Source, IResourceScalingDemandProvider Provider)
        ResolveDemandProvider(IServiceScope scope, string resourceId)
    {
        var source = scope.ServiceProvider.GetRequiredService<IResourceManagerStore>().GetResource(resourceId)
            ?? throw new InvalidOperationException($"Scaling source '{resourceId}' is unavailable.");
        var provider = scope.ServiceProvider.GetServices<IResourceScalingDemandProvider>().SingleOrDefault(p => p.CanRead(source))
            ?? throw new InvalidOperationException($"No scaling demand provider is configured for '{source.EffectiveTypeId}'.");
        return (source, provider);
    }

    public async Task UpdateScalingRulesAsync(string resourceId, ContainerScalingRules rules, CancellationToken token)
    {
        await scalingGate.WaitAsync(token);
        try
        {
            if (!scalers.TryGetValue(resourceId, out var scaler)) return;
            if (rules.MessagesPerReplica > 0)
            {
                using var scope = CreateDemandScope();
                ResolveDemandProvider(scope, rules.SourceResourceId);
            }
            scaler.UpdateRules(rules);
        }
        finally { scalingGate.Release(); }
    }

    private async Task StopScalerAsync(Resource resource, string? revisionId = null, bool disarm = true)
    {
        await scalingGate.WaitAsync();
        try
        {
            if (disarm && hostLifetime?.ApplicationStopping.IsCancellationRequested != true)
                activations.Disarm(resource.EffectiveResourceId, revisionId);
            if (scalers.TryGetValue(resource.EffectiveResourceId, out var scaler) &&
                (revisionId is null || scaler.RevisionId == revisionId))
            {
                scalers.TryRemove(resource.EffectiveResourceId, out _);
                await scaler.DisposeAsync();
            }
        }
        finally { scalingGate.Release(); }
    }

    public void Dispose() => Task.Run(async () => await DisposeAsync()).GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        foreach (var id in scalers.Keys)
            if (scalers.TryRemove(id, out var scaler)) await scaler.DisposeAsync();
    }
}

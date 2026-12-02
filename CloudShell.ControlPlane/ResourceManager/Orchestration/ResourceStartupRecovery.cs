using System.Collections.Concurrent;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.ResourceManager.Orchestration;

public sealed class ResourceStartupRecoveryOptions
{
    public bool Enabled { get; set; }
    public TimeSpan OperationTimeout { get; set; } = TimeSpan.FromMinutes(2);
}

/// <summary>Serializes accepted lifecycle intent with execution across scoped managers.</summary>
public sealed class ResourceStartupRecovery(
    IResourceRuntimeIntentStore intents,
    IEnumerable<IResourceStartupRecoveryPolicy> policies,
    IOptions<ResourceStartupRecoveryOptions> options)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new(StringComparer.OrdinalIgnoreCase);
    public bool Enabled => options.Value.Enabled;
    public TimeSpan OperationTimeout => options.Value.OperationTimeout > TimeSpan.Zero && options.Value.OperationTimeout <= TimeSpan.FromHours(1)
        ? options.Value.OperationTimeout : throw new InvalidOperationException("Invalid startup recovery timeout.");
    public bool CanRecover(Resource resource) => policies.Any(policy => policy.CanRecover(resource));
    public IReadOnlyList<ResourceRuntimeIntent> GetIntents() => Enabled ? intents.GetIntents() : [];

    public async Task<T> SerializeAsync<T>(string resourceId, Func<Task<T>> execute, CancellationToken cancellationToken)
    {
        var gate = gates.GetOrAdd(resourceId, _ => new(1, 1));
        await gate.WaitAsync(cancellationToken);
        try { return await execute(); }
        finally { gate.Release(); }
    }

    public void ValidateRecovery(Resource resource, ResourceAction action)
    {
        if (!CanRecover(resource)) throw new InvalidOperationException("The runtime does not support safe startup recovery.");
        var intent = intents.GetIntents().FirstOrDefault(i => i.ResourceId.Equals(resource.Id, StringComparison.OrdinalIgnoreCase));
        if (intent is not null && intent.ShouldRun != (action.Kind != ResourceActionKind.Stop))
            throw new InvalidOperationException("The resource has conflicting lifecycle intent.");
    }

    public async Task RecordAsync(Resource resource, ResourceAction action, bool recoveringAtStartup, CancellationToken token)
    {
        if (!Enabled || action.Kind is not (ResourceActionKind.Start or ResourceActionKind.Restart or ResourceActionKind.Stop)) return;
        if (recoveringAtStartup)
        {
            ValidateRecovery(resource, action);
            return;
        }
        await intents.SetIntentAsync(resource.Id, action.Kind != ResourceActionKind.Stop, token);
    }
}

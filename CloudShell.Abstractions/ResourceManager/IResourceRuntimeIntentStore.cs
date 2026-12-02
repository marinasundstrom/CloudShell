namespace CloudShell.Abstractions.ResourceManager;

/// <summary>Platform-owned lifecycle intent, independent of observed runtime state.</summary>
public sealed record ResourceRuntimeIntent(string ResourceId, bool ShouldRun);

public interface IResourceRuntimeIntentStore
{
    IReadOnlyList<ResourceRuntimeIntent> GetIntents();
    /// <summary>Records intent only for an existing persisted registration.</summary>
    Task SetIntentAsync(string resourceId, bool shouldRun, CancellationToken cancellationToken = default);
}

/// <summary>Provider promise that lifecycle replay verifies ownership and cannot create duplicate workloads.</summary>
public interface IResourceStartupRecoveryPolicy
{
    bool CanRecover(Resource resource);
}

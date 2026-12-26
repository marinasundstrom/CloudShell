namespace CloudShell.Abstractions.ControlPlane;

/// <summary>Creation events in the currently admitted destination. No executable or storage details.</summary>
public sealed record LifecycleEvent(Guid EventId, string Kind, DateTimeOffset CreatedUtc,
    DateTimeOffset? CompletedUtc, bool CanRetry);

public sealed record LifecycleEventReview(string? TenantId, string EnvironmentId, IReadOnlyList<LifecycleEvent> Events);

public interface ILifecycleEventManager
{
    Task<LifecycleEventReview?> ReviewLifecycleEventsAsync(CancellationToken cancellationToken = default);

    /// <summary>Null for an unavailable target, false if the handler failed, true after durable completion.</summary>
    Task<bool?> RetryLifecycleEventAsync(Guid eventId, CancellationToken cancellationToken = default);
}

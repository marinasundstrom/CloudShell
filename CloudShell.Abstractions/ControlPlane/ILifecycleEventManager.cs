using System.Text.Json.Serialization;

namespace CloudShell.Abstractions.ControlPlane;

[JsonConverter(typeof(JsonStringEnumConverter<PreparationOutcome>))]
public enum PreparationOutcome
{
    Unconfirmed, Succeeded, ScriptUnavailable, LaunchFailed, TimedOut, NonZeroExit, ExecutionFailed
}

[JsonConverter(typeof(JsonStringEnumConverter<PreparationTrigger>))]
public enum PreparationTrigger { Registration, Retry, Startup }

/// <summary>Destination access audit reference. The actor is an issuer-qualified identity fingerprint.</summary>
public sealed record PreparationRetryAudit(string Actor, Guid AuditEventId);

/// <summary>One invocation. Unconfirmed means no durable result was received.</summary>
public sealed record PreparationAttempt(Guid AttemptId, long Number, PreparationTrigger Trigger,
    DateTimeOffset StartedUtc, DateTimeOffset? FinishedUtc, PreparationOutcome Outcome, int? ExitCode)
{
    public PreparationRetryAudit? RetryAudit { get; init; }
}

/// <summary>Creation events in the currently admitted destination. No executable or storage details.</summary>
public sealed record LifecycleEvent(Guid EventId, string Kind, DateTimeOffset CreatedUtc,
    DateTimeOffset? CompletedUtc, bool CanRetry)
{
    public IReadOnlyList<PreparationAttempt> Attempts { get; init; } = [];
}

public sealed record LifecycleEventReview(string? TenantId, string EnvironmentId, IReadOnlyList<LifecycleEvent> Events)
{
    public IReadOnlyList<PreparationAttempt> TenantStartupAttempts { get; init; } = [];
    public IReadOnlyList<PreparationAttempt> EnvironmentStartupAttempts { get; init; } = [];
}

public interface ILifecycleEventManager
{
    Task<LifecycleEventReview?> ReviewLifecycleEventsAsync(CancellationToken cancellationToken = default);

    /// <summary>Null for an unavailable target, false if the handler failed, true after durable completion.</summary>
    Task<bool?> RetryLifecycleEventAsync(Guid eventId, CancellationToken cancellationToken = default);
}

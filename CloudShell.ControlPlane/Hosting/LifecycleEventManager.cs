using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Authentication;

namespace CloudShell.ControlPlane.Hosting;

internal sealed class LifecycleEventManager(ICloudShellAuthorizationService authorization,
    AccessAudit audit, ResourceStorage? storage = null) : ILifecycleEventManager
{
    private bool Authorized() => authorization is ClaimsCloudShellAuthorizationService { CanAdministerLifecycle: true };

    public async Task<LifecycleEventReview?> ReviewLifecycleEventsAsync(CancellationToken cancellationToken = default)
    {
        using var attempt = audit.Begin(authorization, "review-lifecycle", "assignment", cancellationToken);
        if (!Authorized() || storage?.Lifecycle is not { } registration)
        {
            attempt.Outcome = "unavailable";
            return null;
        }
        try
        {
            var review = await Task.Run(registration.Review, cancellationToken);
            if (!Authorized()) return null;
            attempt.Outcome = "reviewed";
            return review;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Provider failures can contain private paths or connection details.
            throw new InvalidOperationException("Lifecycle history is unavailable.");
        }
    }

    public async Task<bool?> RetryLifecycleEventAsync(Guid eventId, CancellationToken cancellationToken = default)
    {
        using var attempt = audit.Begin(authorization, "retry-lifecycle", eventId.ToString("N"), cancellationToken);
        if (eventId == Guid.Empty || !Authorized() || attempt.Actor is "anonymous" or "unidentified" ||
            storage?.Lifecycle is not { } registration)
        {
            attempt.Outcome = "unavailable";
            return null;
        }
        try
        {
            var retry = new AssignmentRetry(eventId, new(attempt.Actor, attempt.EventId),
                () => !cancellationToken.IsCancellationRequested &&
                    authorization is ClaimsCloudShellAuthorizationService { CanAdministerLifecycle: true } claims &&
                    claims.AuditActor == attempt.Actor);
            var applied = await Task.Run(() => registration.Retry(retry), cancellationToken);
            attempt.Outcome = applied ? "completed" : "unavailable";
            return applied ? true : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }
}

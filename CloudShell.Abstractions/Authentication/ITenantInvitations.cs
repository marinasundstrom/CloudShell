namespace CloudShell.Abstractions.Authentication;

public enum TenantAccessLevel { Reader, Contributor }

public sealed record PendingInvitation(string Email, TenantAccessLevel Level, DateTimeOffset Expires);

/// <summary>Local Identity workflow. The invitation code is delivered once, only to the issuing administrator.</summary>
public interface ITenantInvitations
{
    bool? InvitationsPaused { get; }
    Task<bool> SetInvitationsPausedAsync(bool paused, CancellationToken token = default);
    Task<IReadOnlyList<PendingInvitation>> ListAsync(CancellationToken token = default);
    Task<string?> InviteAsync(string email, TenantAccessLevel level, CancellationToken token = default);
    /// <summary>Null suspends access. Only users onboarded by this tenant can be changed.</summary>
    Task<bool> SetAccessAsync(string email, TenantAccessLevel? level, CancellationToken token = default);
    Task<bool> CancelAsync(string email, CancellationToken token = default);
    Task<bool> AcceptAsync(string email, string code, string password, CancellationToken token = default);
}

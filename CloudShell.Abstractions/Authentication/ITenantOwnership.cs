namespace CloudShell.Abstractions.Authentication;

/// <summary>Local signup tenant only. Ownership is never an assignable invitation level.</summary>
public interface ITenantOwnership
{
    bool CanManageOwnership { get; }
    Task<bool> TransferAsync(string memberEmail, string currentPassword, CancellationToken token = default);
    Task<string?> CreateRecoveryCodeAsync(string currentPassword, CancellationToken token = default);
    Task<bool> RecoverAsync(string email, string code, string newPassword, CancellationToken token = default);
}

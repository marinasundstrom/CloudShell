namespace CloudShell.Abstractions.Authentication;

public sealed record TenantSignInReview(string Id, string Email, bool Remove, bool Migrate = false);
public sealed record TenantSignInMethods(string Authority, bool UsesPassword, string? LinkedEmail, TenantSignInReview? Review,
    string? SourceAuthority = null, bool CanMigrate = false, bool Migrated = false);

/// <summary>Manage the current tenant account's optional sign-in method. The host carries the
/// challenge only in protected protocol state. Only the initiating session can confirm it.</summary>
public interface ITenantSignInMethods
{
    Task<TenantSignInMethods?> GetMethodsAsync();
    Task<string?> BeginLinkAsync(bool remove, string? password);
    Task<string?> BeginMigrationAsync();
    Task<bool> ConfirmLinkAsync(string id, CancellationToken token = default);
    void CancelLink(string id);
}

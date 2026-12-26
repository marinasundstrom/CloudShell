namespace CloudShell.Abstractions.Authentication;

public sealed record TenantTransferReview(string Id, string MemberEmail);

/// <summary>Sign-in and transfer verification are separate. A review is bound to the initiating owner session.</summary>
public interface IExternalTenantOwnership
{
    bool CanManageOwnership { get; }
    Task<string?> BeginAsync(string memberEmail, CancellationToken token = default);
    TenantTransferReview? Review();
    Task<bool> ConfirmAsync(string reviewId, CancellationToken token = default);
    void Cancel(string reviewId);
}

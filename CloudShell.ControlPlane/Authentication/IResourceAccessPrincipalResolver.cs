using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Authentication;

/// <summary>
/// Destination-owned exact lookup for access inspection. Return a single trusted
/// directory identity with the destination's issuer, subject, roles and grants.
/// Never accept caller-supplied claims or acquire a token as the selected user.
/// </summary>
public interface IResourceAccessPrincipalResolver
{
    Task<ClaimsPrincipal?> ResolveAsync(string identifier, CancellationToken cancellationToken);

    /// <summary>Report authoritative existence by fingerprint. Omit unknown subjects, including during outages.</summary>
    Task<IReadOnlyDictionary<string, bool>> CheckSubjectsAsync(IReadOnlySet<string> subjects,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, bool>>(new Dictionary<string, bool>());

    static string? SubjectReference(ClaimsPrincipal principal) => OperatorAccessStore.Subject(principal);
}

internal sealed class IdentityAccessPrincipalResolver(IServiceScopeFactory scopes) : IResourceAccessPrincipalResolver
{
    public async Task<IReadOnlyDictionary<string, bool>> CheckSubjectsAsync(IReadOnlySet<string> subjects,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var result = subjects.ToDictionary(subject => subject, _ => false);
        foreach (var id in users.Users.Select(user => user.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var subject = AccessAudit.Reference("identity", id);
            if (subjects.Contains(subject)) result[subject] = true;
        }
        return result;
    }

    public async Task<ClaimsPrincipal?> ResolveAsync(string identifier, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var user = await users.FindByNameAsync(identifier);
        if (user is null) return null;
        cancellationToken.ThrowIfCancellationRequested();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<IdentityUser>>();
        return await factory.CreateAsync(user);
    }
}

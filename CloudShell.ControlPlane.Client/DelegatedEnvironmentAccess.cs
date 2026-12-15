using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client;

/// <summary>
/// Host extension for acquiring a current access token on behalf of the specified user.
/// Use the destination profile to select the audience. Never fall back to app credentials.
/// </summary>
public interface IDelegatedEnvironmentTokenProvider
{
    ValueTask<string> GetAccessTokenAsync(ClaimsPrincipal caller, ControlPlaneEnvironmentConnection destination,
        CancellationToken cancellationToken);
}

public static class DelegatedEnvironmentAccessExtensions
{
    /// <summary>Bind the tenant catalog to the current Blazor authentication state.</summary>
    public static IServiceCollection AddDelegatedEnvironmentAccess<TProvider>(
        this IServiceCollection services, TenantMembershipOptions membership)
        where TProvider : class, IDelegatedEnvironmentTokenProvider
    {
        services.AddScoped<IDelegatedEnvironmentTokenProvider, TProvider>();
        return services.AddTenantEnvironmentAccess<DelegatedEnvironmentCredentialResolver>(membership);
    }
}

internal sealed class DelegatedEnvironmentCredentialResolver : IEnvironmentCredentialResolver, IDisposable
{
    private readonly AuthenticationStateProvider authentication;
    private readonly IDelegatedEnvironmentTokenProvider tokens;
    private long revision;

    public DelegatedEnvironmentCredentialResolver(AuthenticationStateProvider authentication,
        IDelegatedEnvironmentTokenProvider tokens)
    {
        this.authentication = authentication;
        this.tokens = tokens;
        authentication.AuthenticationStateChanged += Invalidate;
    }

    private void Invalidate(Task<AuthenticationState> _) => Interlocked.Increment(ref revision);

    public async ValueTask<ClaimsPrincipal> GetCallerAsync(CancellationToken cancellationToken) =>
        (await authentication.GetAuthenticationStateAsync().WaitAsync(cancellationToken)).User;

    public async ValueTask<ControlPlaneEnvironmentAuthorization> ResolveAsync(ClaimsPrincipal caller,
        ControlPlaneEnvironmentConnection environment, CancellationToken cancellationToken)
    {
        if (environment.BaseAddress.Scheme != Uri.UriSchemeHttps)
            throw new UnauthorizedAccessException("Delegated access requires HTTPS.");

        var version = Volatile.Read(ref revision);
        if (!ReferenceEquals(caller, await GetCallerAsync(cancellationToken)))
            throw new UnauthorizedAccessException("The signed-in user changed.");

        EnsureCurrent(version);
        var snapshot = new ClaimsPrincipal(caller.Identities.Select(identity => identity.Clone()));
        return new(new DelegatedCredential(this, version, snapshot, environment), []);
    }

    private void EnsureCurrent(long version)
    {
        if (version != Volatile.Read(ref revision))
            throw new UnauthorizedAccessException("Authentication changed. Reconnect to the environment.");
    }

    public void Dispose()
    {
        authentication.AuthenticationStateChanged -= Invalidate;
        Interlocked.Increment(ref revision);
    }

    private sealed class DelegatedCredential(DelegatedEnvironmentCredentialResolver owner,
        long version, ClaimsPrincipal caller, ControlPlaneEnvironmentConnection environment) : ControlPlaneCredential
    {
        public override async ValueTask<ControlPlaneAuthenticationResult?> AuthenticateAsync(
            ControlPlaneAuthenticationContext context, CancellationToken cancellationToken = default)
        {
            owner.EnsureCurrent(version);
            if (context.Resource != environment.BaseAddress)
                throw new UnauthorizedAccessException("Unexpected environment destination.");

            var token = await owner.tokens.GetAccessTokenAsync(caller, environment, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            owner.EnsureCurrent(version);
            if (string.IsNullOrWhiteSpace(token))
                throw new UnauthorizedAccessException("No delegated access token is available.");

            return new(new Dictionary<string, string> { ["Authorization"] = "Bearer " + token });
        }
    }
}

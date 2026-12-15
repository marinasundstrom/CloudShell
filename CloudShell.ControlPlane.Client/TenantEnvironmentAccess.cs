using CloudShell.Abstractions.Authorization;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client;

/// <summary>Scoped access for a WebUI serving one tenant. Credentials are resolved only after admission.</summary>
public sealed class TenantEnvironmentAccess(
    ControlPlaneEnvironmentCatalog catalog,
    TenantMembership membership,
    IEnvironmentCredentialResolver credentials) : IControlPlaneEnvironmentAccess
{
    public async Task<IReadOnlyList<ControlPlaneEnvironmentConnection>> ListAccessibleAsync(CancellationToken cancellationToken = default)
    {
        var caller = await credentials.GetCallerAsync(cancellationToken);
        return catalog.Environments.Where(entry => membership.CanEnter(caller, entry.Id)).ToArray();
    }

    public async ValueTask<ControlPlaneEnvironmentAuthorization> AuthorizeAsync(
        ControlPlaneEnvironmentConnection environment, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var caller = await credentials.GetCallerAsync(cancellationToken);
        if (!catalog.TryGet(environment.Id, out var registered) || !ReferenceEquals(registered, environment)
            || !membership.CanEnter(caller, environment.Id))
            throw new UnauthorizedAccessException("Environment access denied.");

        return await credentials.ResolveAsync(caller, environment, cancellationToken);
    }
}

/// <summary>Resolve a credential for this caller and destination, never a shared UI identity.</summary>
public interface IEnvironmentCredentialResolver
{
    ValueTask<ClaimsPrincipal> GetCallerAsync(CancellationToken cancellationToken);

    ValueTask<ControlPlaneEnvironmentAuthorization> ResolveAsync(
        ClaimsPrincipal caller, ControlPlaneEnvironmentConnection environment,
        CancellationToken cancellationToken);
}

public static class TenantEnvironmentAccessExtensions
{
    public static IServiceCollection AddTenantEnvironmentAccess<TResolver>(
        this IServiceCollection services, TenantMembershipOptions options)
        where TResolver : class, IEnvironmentCredentialResolver
    {
        services.AddSingleton(new TenantMembership(options));
        services.AddScoped<IEnvironmentCredentialResolver, TResolver>();
        services.AddScoped<TenantEnvironmentAccess>();
        services.AddScoped<IControlPlaneEnvironmentAccess>(sp => sp.GetRequiredService<TenantEnvironmentAccess>());
        return services;
    }
}

using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using CloudShell.ControlPlane.Client;
using CloudShell.Abstractions.Authorization;

namespace CloudShell.SplitHosting.UI;

/// <summary>Exchange the signed-in user's access token for a single catalog audience.</summary>
public sealed class KeycloakDelegatedTokenProvider(
    IDelegatedCookieSessions sessions,
    IConfiguration configuration,
    IHttpClientFactory clients) : IDelegatedEnvironmentTokenProvider
{
    internal const string Backchannel = "Keycloak.Delegation";

    public async ValueTask<string> GetAccessTokenAsync(ClaimsPrincipal caller,
        ControlPlaneEnvironmentConnection destination, CancellationToken cancellationToken)
    {
        var subject = caller.FindFirst(ClaimTypes.NameIdentifier);
        var token = sessions.GetAccessToken(caller);
        var ended = sessions.GetSessionEnded(caller);
        if (subject is null || string.IsNullOrWhiteSpace(token))
            throw new UnauthorizedAccessException("A matching Keycloak sign-in is required.");

        var options = configuration.GetSection("Authentication:OpenIdConnect");
        var authority = options["Authority"]?.TrimEnd('/');
        if (authority != subject.Issuer || !Uri.TryCreate(authority, UriKind.Absolute, out var issuer) ||
            (issuer.Scheme != Uri.UriSchemeHttps && !(issuer.Scheme == Uri.UriSchemeHttp && issuer.IsLoopback &&
                options.GetValue<bool?>("RequireHttpsMetadata") == false)))
            throw new UnauthorizedAccessException("Unexpected Keycloak authority.");
        var endpoint = new Uri($"{authority}/protocol/openid-connect/token");

        using var client = clients.CreateClient(Backchannel);
        using var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
            ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
            ["subject_token"] = token,
            ["client_id"] = options["ClientId"] ?? throw new InvalidOperationException("Missing Keycloak client ID."),
            ["client_secret"] = options["ClientSecret"] ?? throw new InvalidOperationException("Missing Keycloak client secret."),
            ["audience"] = destination.ConnectionProfile
        });
        using var response = await client.PostAsync(endpoint, request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new UnauthorizedAccessException($"Keycloak rejected the token exchange ({(int)response.StatusCode}).");

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        if (!payload.TryGetProperty("access_token", out var access) || string.IsNullOrWhiteSpace(access.GetString()))
            throw new UnauthorizedAccessException("Keycloak did not issue a delegated access token.");
        if (ended.IsCancellationRequested)
            throw new UnauthorizedAccessException("The delegated sign-in ended.");
        return access.GetString()!;
    }
}

public static class KeycloakDelegationExtensions
{
    public static IServiceCollection AddKeycloakDelegation(this IServiceCollection services, TenantMembershipOptions membership,
        string cookieScheme = "CloudShell.Cookie")
    {
        services.AddDelegatedCookieSessions(cookieScheme);
        services.AddHttpClient(KeycloakDelegatedTokenProvider.Backchannel)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        return services.AddDelegatedEnvironmentAccess<KeycloakDelegatedTokenProvider>(membership);
    }
}

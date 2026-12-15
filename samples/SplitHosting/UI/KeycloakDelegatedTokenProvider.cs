using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using CloudShell.ControlPlane.Client;
using Microsoft.AspNetCore.Authentication;
using CloudShell.Abstractions.Authorization;

namespace CloudShell.SplitHosting.UI;

/// <summary>Exchange the signed-in user's access token for a single catalog audience.</summary>
public sealed class KeycloakDelegatedTokenProvider(
    AuthenticationTicket session,
    IConfiguration configuration,
    IHttpClientFactory clients) : IDelegatedEnvironmentTokenProvider
{
    internal const string Backchannel = "Keycloak.Delegation";

    public async ValueTask<string> GetAccessTokenAsync(ClaimsPrincipal caller,
        ControlPlaneEnvironmentConnection destination, CancellationToken cancellationToken)
    {
        var subject = caller.FindFirst(ClaimTypes.NameIdentifier);
        var signedIn = session.Principal.FindFirst(ClaimTypes.NameIdentifier);
        var token = session.Properties.GetTokenValue("access_token");
        if (subject is null || signedIn is null || subject.Issuer != signedIn.Issuer ||
            subject.Value != signedIn.Value || string.IsNullOrWhiteSpace(token))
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
        return access.GetString()!;
    }
}

public static class KeycloakDelegationExtensions
{
    public static IServiceCollection AddKeycloakDelegation(this IServiceCollection services, TenantMembershipOptions membership)
    {
        services.AddHttpClient(KeycloakDelegatedTokenProvider.Backchannel)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        return services.AddDelegatedEnvironmentAccess<KeycloakDelegatedTokenProvider>(membership);
    }
}

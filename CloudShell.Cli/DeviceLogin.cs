using CloudShell.Abstractions.ControlPlane;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CloudShell.Cli;

internal static class DeviceLogin
{
    internal static async Task<LoginToken> AuthenticateAsync(Uri installation, Action<Uri, string> prompt,
        CancellationToken cancellationToken)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = installation, Timeout = TimeSpan.FromSeconds(30)
        };
        var settings = await http.GetFromJsonAsync<CloudShellLogin>("api/auth/v1/cli", cancellationToken)
            ?? throw new InvalidDataException();
        Uri device = new(installation, "api/auth/v1/cli/device");
        Uri token = new(installation, "api/auth/v1/cli/token");
        Uri verify = new(installation, "api/auth/v1/cli/approve");
        Uri? issuer = null;
        if (settings.Authority is { } authority)
        {
            issuer = new Uri(authority, UriKind.Absolute);
            if (!Trusted(issuer, installation.IsLoopback)) throw new InvalidDataException();
            var metadata = await http.GetFromJsonAsync<JsonElement>(
                authority.TrimEnd('/') + "/.well-known/openid-configuration", cancellationToken);
            if (metadata.GetProperty("issuer").GetString() != authority) throw new InvalidDataException();
            device = Endpoint(issuer, metadata, "device_authorization_endpoint");
            token = Endpoint(issuer, metadata, "token_endpoint");
        }
        using var request = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId, ["scope"] = settings.Scope
        });
        using var challenge = await http.PostAsync(device, request, cancellationToken);
        challenge.EnsureSuccessStatusCode();
        var grant = await challenge.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        if (issuer is not null) verify = Endpoint(issuer, grant, "verification_uri");
        var code = grant.GetProperty("user_code").GetString();
        if (code is not { Length: > 0 and <= 64 } || !code.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            throw new InvalidDataException();
        var seconds = grant.GetProperty("expires_in").GetInt32();
        if (seconds <= 0) throw new InvalidDataException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Min(seconds, 900)));
        var interval = grant.TryGetProperty("interval", out var poll) ? Math.Max(1, poll.GetInt32()) : 5;
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["client_id"] = settings.ClientId,
            ["device_code"] = grant.GetProperty("device_code").GetString()!
        };
        prompt(verify, code);
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(interval), timeout.Token);
            using var form = new FormUrlEncodedContent(fields);
            using var response = await http.PostAsync(token, form, timeout.Token);
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                switch (result.GetProperty("error").GetString())
                {
                    case "authorization_pending": continue;
                    case "slow_down": interval += 5; continue;
                    case "access_denied": throw new UnauthorizedAccessException();
                }
            }
            response.EnsureSuccessStatusCode();
            if (!string.Equals(result.GetProperty("token_type").GetString(), "Bearer", StringComparison.OrdinalIgnoreCase) ||
                result.GetProperty("access_token").GetString() is not { Length: > 0 } value ||
                !result.GetProperty("expires_in").TryGetInt32(out var lifetime) || lifetime <= 0)
                throw new InvalidDataException();
            return new(value, DateTimeOffset.UtcNow.AddSeconds(lifetime));
        }
    }

    private static bool Trusted(Uri uri, bool allowLoopback) =>
        (!uri.IsLoopback || allowLoopback) && (uri.Scheme == "https" || uri.IsLoopback && uri.Scheme == "http") &&
        uri.UserInfo == "" && uri.Fragment == "" && uri.Query == "";

    private static Uri Endpoint(Uri issuer, JsonElement document, string key)
    {
        var uri = new Uri(document.GetProperty(key).GetString()!, UriKind.Absolute);
        if (!Trusted(uri, issuer.IsLoopback) || uri.GetLeftPart(UriPartial.Authority) != issuer.GetLeftPart(UriPartial.Authority))
            throw new InvalidDataException();
        return uri;
    }
}

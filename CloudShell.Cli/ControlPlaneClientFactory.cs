using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Client;

namespace CloudShell.Cli;

internal sealed record ControlPlaneTarget(Uri Address, SavedContext? Selection = null)
{
    public static implicit operator ControlPlaneTarget(Uri address) => new(address);
}

internal static class ControlPlaneClientFactory
{
    public static async Task<ControlPlaneApiClient> CreateAsync(
        ControlPlaneTarget target,
        string? bearerToken,
        CancellationToken cancellationToken)
    {
        if (target.Selection is { } saved)
        {
            try
            {
                var installation = await ContextCommand.ClientAsync(target.Address, saved.Profile, bearerToken, cancellationToken);
                var binding = await installation.ConnectAsync(saved.Context.Identity.EnvironmentId, saved.Context, cancellationToken);
                return new ControlPlaneApiClient(binding, binding.ControlPlane);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException("Active context unavailable. Check access with cloudshell context show.");
            }
        }

        var httpClient = new HttpClient
        {
            BaseAddress = NormalizeBaseAddress(target.Address)
        };
        var resolvedBearerToken = await CliCredentialResolver.ResolveBearerTokenAsync(
            bearerToken,
            cancellationToken);
        if (!string.IsNullOrWhiteSpace(resolvedBearerToken))
        {
            httpClient.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", resolvedBearerToken);
        }

        return new ControlPlaneApiClient(httpClient, new RemoteControlPlane(httpClient));
    }

    private static Uri NormalizeBaseAddress(Uri baseUrl)
    {
        var value = baseUrl.ToString();
        return value.EndsWith("/", StringComparison.Ordinal)
            ? baseUrl
            : new Uri(value + "/", UriKind.Absolute);
    }
}

internal sealed class ControlPlaneApiClient(
    IDisposable connection,
    IControlPlane controlPlane) : IDisposable
{
    public IControlPlane ControlPlane { get; } = controlPlane;

    public void Dispose() => connection.Dispose();
}

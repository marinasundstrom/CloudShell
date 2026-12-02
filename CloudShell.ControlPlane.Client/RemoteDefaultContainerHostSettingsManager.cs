using System.Net;
using System.Net.Http.Json;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Client;

public sealed class RemoteDefaultContainerHostSettingsManager(HttpClient client) : IDefaultContainerHostSettingsManager
{
    private const string Path = "api/control-plane/v1/container-host-settings";

    public async Task<DefaultContainerHostSettingsSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(Path, cancellationToken);
        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<DefaultContainerHostSettingsSnapshot>(cancellationToken)
            ?? throw new InvalidOperationException("The Control Plane returned empty container host settings.");
    }

    public async Task<DefaultContainerHostSettingsResult> SaveAsync(
        DefaultContainerHostSettings settings, CancellationToken cancellationToken = default)
    {
        using var response = await client.PutAsJsonAsync(Path, settings, cancellationToken);
        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<DefaultContainerHostSettingsResult>(cancellationToken)
            ?? throw new InvalidOperationException("The Control Plane returned an empty settings result.");
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("You do not have permission to access default container host settings.");
        response.EnsureSuccessStatusCode();
    }
}

using System.Net;
using System.Net.Http.Json;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Client;

public sealed class RemoteResourceTagColorManager(HttpClient client) : IResourceTagColorManager
{
    private const string Path = "api/control-plane/v1/tag-colors";
    public async Task<IReadOnlyDictionary<string, string>> GetAsync(CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(Path, cancellationToken);
        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(cancellationToken) ?? new();
    }
    public async Task<bool> CanConfigureAsync(CancellationToken cancellationToken = default)
    {
        using var response = await client.GetAsync(Path + "/can-configure", cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            return false;
        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<bool>(cancellationToken);
    }

    public async Task SetAsync(ResourceTagColorUpdate update, CancellationToken cancellationToken = default)
    {
        using var response = await client.PutAsJsonAsync(Path, update, cancellationToken);
        EnsureSuccess(response);
    }
    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("You do not have permission to change shared tag colors.");
        response.EnsureSuccessStatusCode();
    }
}

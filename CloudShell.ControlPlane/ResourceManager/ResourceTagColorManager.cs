using System.Text.Json;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.ResourceManager;

public sealed class ResourceTagColorManager(IConfiguration configuration, IHostEnvironment environment,
    ICloudShellAuthorizationService authorization) : IResourceTagColorManager
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly string path = CloudShellDataDirectory.ResolvePath("Data/resource-tag-colors.json", configuration, environment);

    public async Task<IReadOnlyDictionary<string, string>> GetAsync(CancellationToken cancellationToken = default)
    {
        if (!authorization.IsAuthenticated) throw new UnauthorizedAccessException("Sign in to read tag colors.");
        await Gate.WaitAsync(cancellationToken);
        try { return await ReadAsync(cancellationToken); }
        finally { Gate.Release(); }
    }

    public Task<bool> CanConfigureAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(authorization.IsAuthenticated && authorization.HasPermission(CloudShellPermissions.ControlPlane.Configure));

    public async Task SetAsync(ResourceTagColorUpdate update, CancellationToken cancellationToken = default)
    {
        if (!await CanConfigureAsync(cancellationToken))
            throw new UnauthorizedAccessException("Changing shared tag colors requires control-plane.configure.");
        var tag = ResourceTagColors.Normalize(update.Tag);
        ResourceTagColors.ValidateColor(update.Color);
        await Gate.WaitAsync(cancellationToken);
        try
        {
            var values = await ReadAsync(cancellationToken);
            if (update.Color is null) values.Remove(tag); else values[tag] = update.Color;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(values), cancellationToken);
                File.Move(temporary, path, overwrite: true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        finally { Gate.Release(); }
    }

    private async Task<Dictionary<string, string>> ReadAsync(CancellationToken token) => !File.Exists(path)
        ? new(StringComparer.OrdinalIgnoreCase)
        : new(JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(path, token))
            ?? throw new JsonException("Invalid tag color settings."), StringComparer.OrdinalIgnoreCase);
}

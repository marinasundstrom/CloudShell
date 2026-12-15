using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.Components;

/// <summary>One shared color snapshot per UI circuit, with bounded refresh.</summary>
public sealed class ResourceTagColorState(IServiceProvider services)
{
    private IReadOnlyDictionary<string, string> colors = new Dictionary<string, string>();
    private DateTimeOffset loadedAt;
    private readonly SemaphoreSlim gate = new(1, 1);
    public event Action? Changed;
    public string Resolve(string key, string value) => colors.GetValueOrDefault(ResourceTagColors.Identity(key, value)) is { } color && ResourceTagColors.Palette.Contains(color)
        ? color : ResourceTagColors.Default(key, value);
    public string Override(string key, string value) => colors.GetValueOrDefault(ResourceTagColors.Identity(key, value)) ?? "";
    public async Task LoadAsync()
    {
        if (DateTimeOffset.UtcNow - loadedAt < TimeSpan.FromSeconds(30)) return;
        await gate.WaitAsync();
        try
        {
            if (DateTimeOffset.UtcNow - loadedAt < TimeSpan.FromSeconds(30)) return;
            if (services.GetService<IResourceTagColorManager>() is { } manager) colors = await manager.GetAsync();
            loadedAt = DateTimeOffset.UtcNow;
        }
        catch (Exception exception) when (exception is HttpRequestException or UnauthorizedAccessException or IOException) { loadedAt = DateTimeOffset.UtcNow; }
        finally { gate.Release(); }
    }
    public async Task SaveAsync(string tag, string? color)
    {
        var manager = services.GetRequiredService<IResourceTagColorManager>();
        await manager.SetAsync(new(tag, color));
        await gate.WaitAsync();
        try { colors = await manager.GetAsync(); loadedAt = DateTimeOffset.UtcNow; }
        finally { gate.Release(); }
        Changed?.Invoke();
    }
}

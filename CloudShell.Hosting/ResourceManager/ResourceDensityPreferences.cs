using CloudShell.Abstractions.Shell;

namespace CloudShell.Hosting.ResourceManager;

internal sealed class ResourceDensityPreferences(ICloudShellUserSettingsProvider settings)
{
    private const string SettingKey = "operations.density";
    private Task? initialization;
    public bool Comfortable { get; private set; }
    public event Action? Changed;

    public Task InitializeAsync() => initialization ??= LoadAsync();

    private async Task LoadAsync()
    {
        Comfortable = (await settings.GetSettingAsync(SettingKey))?.Value == "comfortable";
        // Each consumer awaits initialization and renders on completion. Only edits need a notification.
    }

    public async Task SetAsync(bool comfortable)
    {
        await settings.SetSettingAsync(SettingKey, comfortable ? "comfortable" : "compact");
        Comfortable = comfortable;
        initialization = Task.CompletedTask;
        Changed?.Invoke();
    }
}

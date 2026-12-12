using CloudShell.Abstractions.Shell;
using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceDensityPreferencesTests
{
    [Fact]
    public async Task LoadsExistingPreferenceAndNotifiesOtherViewsWhenChanged()
    {
        var settings = new Settings { Value = "comfortable" };
        var density = new ResourceDensityPreferences(settings);
        var notifications = 0;
        density.Changed += () => notifications++;
        await density.InitializeAsync();
        Assert.True(density.Comfortable);
        Assert.Equal(0, notifications);
        await density.SetAsync(false);
        Assert.False(density.Comfortable);
        Assert.Equal("compact", settings.Value);
        Assert.Equal("operations.density", settings.Key);
        Assert.Equal(1, notifications);
    }

    [Fact]
    public async Task FailedSavePreservesCurrentMode()
    {
        var settings = new Settings { Value = "comfortable" };
        var density = new ResourceDensityPreferences(settings);
        await density.InitializeAsync();
        settings.FailSave = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => density.SetAsync(false));
        Assert.True(density.Comfortable);
    }

    private sealed class Settings : ICloudShellUserSettingsProvider
    {
        public string? Value;
        public string? Key;
        public bool FailSave;
        public Task<CloudShellUserSetting?> GetSettingAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Value is null ? null : new CloudShellUserSetting(key, Value, DateTimeOffset.UtcNow));
        public Task SetSettingAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            if (FailSave) throw new InvalidOperationException("Test storage failure");
            Key = key;
            Value = value;
            return Task.CompletedTask;
        }
        public Task<IReadOnlyDictionary<string, CloudShellUserSetting>> GetSettingsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RemoveSettingAsync(string key, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

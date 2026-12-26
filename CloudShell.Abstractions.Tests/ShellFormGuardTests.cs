using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Components;
using CloudShell.Hosting.Components.Pages.Account;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.Hosting.ResourceManager;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CloudShell.Abstractions.Tests;

public sealed class ShellFormGuardTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Fact]
    public void PasswordOnlyEditsWarnWithoutExposingValues()
    {
        using var users = new Users();
        var state = Attach(users);
        var input = typeof(Users).GetProperty("Input", Private)!.GetValue(users)!;
        var password = input.GetType().GetProperty("Password")!;
        password.SetValue(input, "private input");
        Track(users);
        Assert.Empty(Assert.Single(state.PendingEditors).Changes);
        password.SetValue(input, "");
        Track(users);
        Assert.False(state.HasChanges);
    }

    [Fact]
    public async Task OrchestrationAdministrationIsRecheckedBeforeApplyingChanges()
    {
        var selection = new LocalResourceOrchestrationSettings();
        using var services = new ServiceCollection()
            .AddSingleton<IResourceOrchestrationSettings>(selection).BuildServiceProvider();
        using var settings = new ResourceManagerSettings();
        var auth = new Administration();
        void Set(string name, object value) => typeof(ResourceManagerSettings).GetProperty(name, Private)!.SetValue(settings, value);
        Set("Services", services);
        Set("Authorization", auth);
        Set("ResourceManagerUiOptions", Options.Create(new ResourceManagerUiOptions()));
        Set("SelectedOrchestratorId", "another");
        var readOnly = typeof(ResourceManagerSettings).GetProperty("OrchestrationReadOnly", Private)!;
        Assert.False((bool)readOnly.GetValue(settings)!);
        auth.Configure = false;
        Assert.True((bool)readOnly.GetValue(settings)!);
        var save = typeof(ResourceManagerSettings).GetMethod("SaveSettingsAsync", Private)!;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => (Task)save.Invoke(settings, null)!);
        Assert.Equal(ResourceOrchestratorSelection.Default, selection.Get());
    }

    private sealed class Administration : ICloudShellAuthorizationService
    {
        public bool Configure { get; set; } = true;
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) =>
            permission is CloudShellPermissions.Resources.Manage or CloudShellPermissions.Shell.Configure ||
            Configure && permission == CloudShellPermissions.ControlPlane.Configure;
        public bool CanAccessResourceGroup(string? group, string permission) => false;
        public bool CanAccessResource(string resource, string? group, string permission) => false;
    }

    [Fact]
    public void RevertingDisplayPreferencesRemovesTheWarning()
    {
        using var settings = new ResourceManagerSettings();
        using var services = new ServiceCollection().BuildServiceProvider();
        typeof(ResourceManagerSettings).GetProperty("Services", Private)!.SetValue(settings, services);
        typeof(ResourceManagerSettings).GetProperty("ResourceManagerUiOptions", Private)!
            .SetValue(settings, Options.Create(new ResourceManagerUiOptions()));
        var state = Attach(settings);
        var selected = typeof(ResourceManagerSettings).GetProperty("SelectedEnableDisplayNames", Private)!;
        selected.SetValue(settings, false);
        Track(settings);
        Assert.True(state.HasChanges);
        selected.SetValue(settings, true);
        Track(settings);
        Assert.False(state.HasChanges);
    }

    private static UnsavedChangesState Attach(object form)
    {
        var state = new UnsavedChangesState();
        form.GetType().GetField("Editor", Private)!.SetValue(form, state.Register("Form"));
        return state;
    }

    private static void Track(object form) => form.GetType().GetMethod("TrackChanges", Private)!.Invoke(form, null);
}

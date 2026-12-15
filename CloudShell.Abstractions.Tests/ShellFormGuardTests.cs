using System.Reflection;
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

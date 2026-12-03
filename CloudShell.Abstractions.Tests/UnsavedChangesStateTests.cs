using CloudShell.Components;

namespace CloudShell.Abstractions.Tests;

public sealed class UnsavedChangesStateTests
{
    [Theory]
    [InlineData(typeof(CloudShell.ControlPlane.Providers.UI.Configuration.Pages.ConfigurationStoreValues), "AddSetting")]
    [InlineData(typeof(CloudShell.ControlPlane.Providers.UI.Configuration.Pages.SecretsVaultSecrets), "AddSecret")]
    [InlineData(typeof(CloudShell.ControlPlane.Providers.UI.Configuration.Pages.SecretsVaultCertificates), "AddCertificate")]
    public async Task OperationalPanelEditsBlockNavigationUntilDiscarded(Type panelType, string addMethod)
    {
        var state = new UnsavedChangesState();
        var panel = Activator.CreateInstance(panelType)!;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        panelType.GetProperty("UnsavedChanges", flags)!.SetValue(panel, state);
        panelType.GetMethod("OnInitialized", flags)!.Invoke(panel, null);
        Assert.False(state.HasChanges);
        panelType.GetMethod(addMethod, flags)!.Invoke(panel, null);
        if (addMethod == "AddSetting")
        {
            Assert.False(state.HasChanges); // An untouched blank row has no unsaved values.
            var settings = (System.Collections.IList)panelType.GetProperty("Settings", flags)!.GetValue(panel)!;
            var setting = settings[0]!;
            setting.GetType().GetProperty("Name")!.SetValue(setting, "region");
            panelType.GetMethod("ClearSaved", flags)!.Invoke(panel, null);
        }
        Assert.True(state.HasChanges);
        Assert.False(await state.ConfirmNavigationAsync(_ => Task.FromResult(false)));
        Assert.True(state.HasChanges); // Stay must retain the panel's pending edits.
        ((IDisposable)panel).Dispose();
        Assert.False(state.HasChanges);
    }

    [Fact]
    public async Task FieldSummariesAreSafeAndChangingTheDraftInvalidatesApproval()
    {
        var state = new UnsavedChangesState();
        using var editor = state.Register("Form");
        List<UnsavedFieldChange> changes = [];
        UnsavedFieldChange.Compare(changes, "Replicas", 2, 3, showValues: true);
        UnsavedFieldChange.Compare(changes, "Secret", "old-secret", "new-secret");
        editor.UpdateChanges(changes);
        Assert.Equal("2", editor.Changes[0].SavedValue);
        Assert.Equal("3", editor.Changes[0].ProposedValue);
        Assert.Null(editor.Changes[1].SavedValue);
        Assert.Null(editor.Changes[1].ProposedValue);
        Assert.False(await state.ConfirmNavigationAsync(_ =>
        {
            editor.UpdateChanges([new("Replicas", "2", "4")]);
            return Task.FromResult(true);
        }));
        editor.UpdateChanges([]);
        Assert.False(state.HasChanges);
        Assert.True(await state.ConfirmNavigationAsync(_ => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task CleanEditorsDoNotPrompt()
    {
        var state = new UnsavedChangesState();
        using var editor = state.Register("Tags");
        Assert.True(await state.ConfirmNavigationAsync(_ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmationNeverClearsDraftsBeforeNavigation(bool discard)
    {
        var state = new UnsavedChangesState();
        using var tags = state.Register("Tags");
        using var layout = state.Register("Layout");
        tags.Update(true); layout.Update(true);
        Assert.Equal(discard, await state.ConfirmNavigationAsync(_ => Task.FromResult(discard)));
        Assert.True(tags.IsDirty);
        Assert.True(layout.IsDirty);
        Assert.Equal(2, state.EditorNames.Count);
    }

    [Fact]
    public async Task SaveInProgressCannotBeDiscarded()
    {
        var state = new UnsavedChangesState();
        using var editor = state.Register("Configuration");
        editor.Update(true, isBusy: true);
        Assert.False(await state.ConfirmNavigationAsync(_ => Task.FromResult(true)));
        // A failed save ends busy state but preserves the dirty draft.
        editor.Update(true);
        Assert.True(state.HasChanges);
        Assert.True(await state.ConfirmNavigationAsync(_ => Task.FromResult(true)));
    }

    [Fact]
    public async Task NewDirtyEditorInvalidatesEarlierApproval()
    {
        var state = new UnsavedChangesState();
        using var first = state.Register("First");
        using var second = state.Register("Second");
        first.Update(true);
        Assert.False(await state.ConfirmNavigationAsync(_ =>
        {
            second.Update(true);
            return Task.FromResult(true);
        }));
    }

    [Fact]
    public async Task CompletedSaveAllowsNavigationWithoutDiscardingOtherEditors()
    {
        var state = new UnsavedChangesState();
        using var editor = state.Register("Configuration");
        editor.Update(true, true);
        Assert.True(await state.ConfirmNavigationAsync(_ =>
        {
            editor.Update(false);
            return Task.FromResult(true);
        }));
        Assert.False(state.HasChanges);
    }

    [Fact]
    public async Task SupersededNavigationCannotUseOldApproval()
    {
        var state = new UnsavedChangesState();
        using var editor = state.Register("Tags");
        using var cancellation = new CancellationTokenSource();
        editor.Update(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => state.ConfirmNavigationAsync(_ =>
        {
            cancellation.Cancel();
            return Task.FromResult(true);
        }, cancellation.Token));
        Assert.True(state.HasChanges);
    }

    [Fact]
    public void NotificationsOnlyFireOnStateChangesAndDisposedEditorsCannotBlock()
    {
        var state = new UnsavedChangesState();
        var notifications = 0;
        state.Changed += () => notifications++;
        var editor = state.Register("Tags");
        editor.Update(false);
        editor.Update(true);
        editor.Update(true);
        Assert.Equal(1, notifications);
        editor.Dispose(); editor.Dispose(); editor.Update(true);
        Assert.Equal(2, notifications);
        Assert.False(state.HasChanges);
        Assert.Empty(state.EditorNames);
    }
}

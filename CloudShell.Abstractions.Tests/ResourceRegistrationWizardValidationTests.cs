using System.Reflection;
using CloudShell.Components;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceRegistrationWizardValidationTests
{
    [Fact]
    public void CorrectingStepInputClearsItsDisplayedValidationError()
    {
        var name = "";
        var wizard = new ResourceRegistrationWizard<object>
        {
            Steps = [new("Basics", _ => { }, () => string.IsNullOrWhiteSpace(name) ? "Name is required." : null)]
        };
        Set(wizard, "StepValidationFailed", true);
        Set(wizard, "ValidationError", "Name is required.");
        Assert.Equal("Name is required.", DisplayedError(wizard));
        name = "service";
        Assert.Null(DisplayedError(wizard));
    }

    [Fact]
    public void CreationFailureIsNotHiddenByValidStepInput()
    {
        var wizard = new ResourceRegistrationWizard<object>
        {
            Steps = [new("Review", _ => { }, () => null)]
        };
        Set(wizard, "ValidationError", "Creation failed.");
        Assert.Equal("Creation failed.", DisplayedError(wizard));
    }

    [Fact]
    public async Task RegistrationProtectsTransientInputAndBusyOrFailedCreates()
    {
        var state = new UnsavedChangesState();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var wizard = new ResourceRegistrationWizard<Model>
        {
            Draft = new(),
            OnCreate = Microsoft.AspNetCore.Components.EventCallback.Factory.Create(this, () => pending.Task)
        };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = wizard.GetType();
        object? Call(string method) => type.GetMethod(method, flags)!.Invoke(wizard, null);
        type.GetProperty("Changes", flags)!.SetValue(wizard, state);
        type.GetProperty("Navigation", flags)!.SetValue(wizard, new TestNavigation());
        Call("OnInitialized");
        Call("TrackChanges");
        Assert.False(state.HasChanges);
        Call("TrackInput");
        Assert.True(state.HasChanges);
        Assert.False(state.CanKeepDraft);
        Call("TrackChange");
        Assert.False(state.HasChanges);
        wizard.Draft.Name = "unsaved";
        Call("TrackChanges");
        Assert.True(state.CanKeepDraft);
        using (var other = state.Register("Other editor"))
        {
            other.Update(true);
            Assert.False(await state.ConfirmDepartureAsync(_ => Task.FromResult(UnsavedChangesState.Departure.KeepDraft)));
        }
        var save = (Task)Call("CreateAsync")!;
        Assert.True(state.IsBusy);
        Assert.False(await state.ConfirmDepartureAsync(_ => Task.FromResult(UnsavedChangesState.Departure.Discard)));
        pending.SetResult(); // A failed create returns without calling CompleteAsync.
        await save;
        Assert.False(state.IsBusy);
        Assert.True(state.HasChanges);
        Assert.True(state.CanKeepDraft);
        await wizard.CompleteAsync();
        Assert.False(state.HasChanges);
    }

    private sealed class Model
    {
        public string Name { get; set; } = "";
    }

    private sealed class TestNavigation : Microsoft.AspNetCore.Components.NavigationManager
    {
        public TestNavigation() => Initialize("https://test.example/", "https://test.example/resources/add");
    }

    private static void Set(object wizard, string name, object value) => wizard.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(wizard, value);
    private static string? DisplayedError(object wizard) => (string?)wizard.GetType()
        .GetProperty("CurrentValidationError", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wizard);
}

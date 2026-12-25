using System.Reflection;
using System.Text.Json;
using CloudShell.Components;
using Microsoft.AspNetCore.Components;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceRegistrationWizardValidationTests
{
    [Fact]
    public void CorrectingStepInputClearsItsDisplayedValidationError()
    {
        var name = "";
        using var wizard = WithStep(new("Basics", _ => { },
            () => string.IsNullOrWhiteSpace(name) ? "Name is required." : null));
        Set(wizard, "StepValidationFailed", true);
        Set(wizard, "ValidationError", "Name is required.");
        Assert.Equal("Name is required.", DisplayedError(wizard));
        name = "service";
        Assert.Null(DisplayedError(wizard));
    }

    [Fact]
    public void CreationFailureIsNotHiddenByValidStepInput()
    {
        using var wizard = WithStep(new("Review", _ => { }, () => null));
        Set(wizard, "ValidationError", "Creation failed.");
        Assert.Equal("Creation failed.", DisplayedError(wizard));
    }

    [Fact]
    public async Task RegistrationProtectsTransientInputAndBusyOrFailedCreates()
    {
        var state = new UnsavedChangesState();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var wizard = CreateWizard(state, EventCallback.Factory.Create(this, () => pending.Task));
        object? Call(string method) => wizard.GetType().GetMethod(method, Flags)!.Invoke(wizard, null);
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheOriginalCircuitAndRouteCanConsumeAKeptDraft(bool invalidate)
    {
        var state = new UnsavedChangesState();
        using (var wizard = CreateWizard(state))
        {
            wizard.Draft.Name = "orders";
            wizard.GetType().GetMethod("TrackChanges", Flags)!.Invoke(wizard, null);
            Assert.True(await state.ConfirmDepartureAsync(_ => Task.FromResult(UnsavedChangesState.Departure.KeepDraft)));
            Assert.Null(Take(state)); // Approval alone must not capture an open editor.
        }

        Assert.True(state.HasRetainedDrafts);
        Assert.True(await state.ConfirmNavigationAsync(_ => throw new InvalidOperationException()));
        Assert.False(await state.ConfirmNavigationAsync(_ => Task.FromResult(false), default, leavingCircuit: true));
        Assert.True(state.HasRetainedDrafts);
        Assert.Null(Take(new UnsavedChangesState()));
        Assert.Null(Take(state, "resources/add?type=other"));
        Assert.Null(Take(state, id: "another"));
        if (invalidate) state.ClearDrafts();
        var saved = Take(state);
        if (invalidate) Assert.Null(saved);
        else Assert.Equal("orders", JsonSerializer.Deserialize<ResourceRegistrationWizard<Model>.DraftSnapshot>(saved!)!.Model.Name);
        Assert.Null(Take(state));
    }

    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Route = "resources/add?type=network";

    private static string? Take(UnsavedChangesState state, string route = Route, string id = "first") =>
        (string?)typeof(UnsavedChangesState).GetMethod("TakeDraft", Flags)!.Invoke(state, [(typeof(Model), route, id)]);

    private static ResourceRegistrationWizard<Model> CreateWizard(UnsavedChangesState state, EventCallback create = default)
    {
        var wizard = new ResourceRegistrationWizard<Model>();
        ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Draft"] = new Model(), ["DraftId"] = "first", ["OnCreate"] = create
        }).SetParameterProperties(wizard);
        var type = wizard.GetType();
        type.GetProperty("Changes", Flags)!.SetValue(wizard, state);
        type.GetProperty("Navigation", Flags)!.SetValue(wizard, new TestNavigation());
        type.GetMethod("OnInitialized", Flags)!.Invoke(wizard, null);
        return wizard;
    }

    private static ResourceRegistrationWizard<object> WithStep(ResourceRegistrationWizardStep step)
    {
        var wizard = new ResourceRegistrationWizard<object>();
        ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Steps"] = new[] { step }
        }).SetParameterProperties(wizard);
        return wizard;
    }

    private sealed class Model
    {
        public string Name { get; set; } = "";
    }

    private sealed class TestNavigation : NavigationManager
    {
        public TestNavigation() => Initialize("https://test.example/", "https://test.example/" + Route);
    }

    private static void Set(object wizard, string name, object value) => wizard.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(wizard, value);
    private static string? DisplayedError(object wizard) => (string?)wizard.GetType()
        .GetProperty("CurrentValidationError", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wizard);
}

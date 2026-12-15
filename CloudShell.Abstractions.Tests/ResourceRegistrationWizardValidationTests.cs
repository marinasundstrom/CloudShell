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

    private static void Set(object wizard, string name, object value) => wizard.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(wizard, value);
    private static string? DisplayedError(object wizard) => (string?)wizard.GetType()
        .GetProperty("CurrentValidationError", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(wizard);
}

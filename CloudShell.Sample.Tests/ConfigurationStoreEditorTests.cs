using System.Collections;
using System.Reflection;
using CloudShell.ControlPlane.Providers.UI.Configuration.Pages;

namespace CloudShell.Sample.Tests;

public sealed class ConfigurationStoreEditorTests
{
    [Fact]
    public void RevertingValueAndRemovingDraftClearsDirtyState()
    {
        var editor = new ConfigurationStoreValues();
        var row = Add(editor, "Mode", "Development");
        Invoke(editor, "AcceptChanges");
        Set(row, "Value", "Production");
        Invoke(editor, "ClearSaved");
        Assert.True(Dirty(editor));
        Set(row, "Value", "Development");
        Invoke(editor, "ClearSaved");
        Assert.False(Dirty(editor));
        var draft = Add(editor, "New", "Value");
        Invoke(editor, "ClearSaved");
        Assert.True(Dirty(editor));
        Invoke(editor, "RemoveSetting", draft);
        Assert.False(Dirty(editor));
    }

    [Fact]
    public void EmptyDraftDoesNotWarnButUnnamedValueIsProtected()
    {
        var editor = new ConfigurationStoreValues();
        Invoke(editor, "AcceptChanges");
        var row = Add(editor, null, null);
        Invoke(editor, "ClearSaved");
        Assert.False(Dirty(editor));
        Set(row, "Value", "Unsaved input");
        Invoke(editor, "ClearSaved");
        Assert.True(Dirty(editor));
        Assert.Null(Invoke(editor, "BuildSettings"));
        Assert.Equal("Enter a name for each configuration value before saving.", Property(editor, "ErrorMessage"));
    }

    [Fact]
    public void RestoringDeletedSettingClearsDeletionWarning()
    {
        var editor = new ConfigurationStoreValues();
        var row = Add(editor, "Mode", "Development");
        Invoke(editor, "AcceptChanges");
        Invoke(editor, "RemoveSetting", row);
        Assert.True(Dirty(editor));
        Assert.Single((IEnumerable<string>)Property(editor, "RemovedExistingSettings")!);
        Add(editor, "Mode", "Development");
        Invoke(editor, "ClearSaved");
        Assert.False(Dirty(editor));
        Assert.Empty((IEnumerable<string>)Property(editor, "RemovedExistingSettings")!);
    }

    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object Add(ConfigurationStoreValues editor, string? name, string? value)
    {
        var type = typeof(ConfigurationStoreValues).GetNestedType("SettingInput", BindingFlags.NonPublic)!;
        var row = Activator.CreateInstance(type, nonPublic: true)!;
        Set(row, "Name", name);
        Set(row, "Value", value);
        ((IList)Property(editor, "Settings")!).Add(row);
        return row;
    }
    private static void Set(object row, string name, string? value) => row.GetType().GetProperty(name)!.SetValue(row, value);
    private static object? Property(object editor, string name) => editor.GetType().GetProperty(name, PrivateInstance)!.GetValue(editor);
    private static bool Dirty(object editor) => (bool)editor.GetType().GetField("Dirty", PrivateInstance)!.GetValue(editor)!;
    private static object? Invoke(object editor, string method, params object[] args) => editor.GetType().GetMethod(method, PrivateInstance)!.Invoke(editor, args);
}

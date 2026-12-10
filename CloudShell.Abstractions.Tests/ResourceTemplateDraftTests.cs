using System.Reflection;
using CloudShell.Components;
using CloudShell.Hosting.Components.Pages.Resources;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceTemplateDraftTests
{
    [Fact]
    public void DraftRegistersSafeSummaryAndRevertClearsIt()
    {
        var (page, state) = Create();
        Invoke(page, "ImportDocumentChanged", "private template values");
        var field = Assert.Single(Assert.Single(state.PendingEditors).Changes);
        Assert.Equal("Template document", field.Field);
        Assert.Null(field.SavedValue);
        Assert.Null(field.ProposedValue);
        Invoke(page, "ImportDocumentChanged", "");
        Assert.False(state.HasChanges);
        page.Dispose();
    }

    [Fact]
    public async Task ExportDoesNotOverwriteDraftButCanPopulatePristineImporter()
    {
        var (page, state) = Create();
        Set(page, "ExportDocument", "exported template");
        await (Task)Invoke(page, "PopulateImportFromExportAsync")!;
        Assert.Equal("exported template", Get(page, "ImportDocument"));
        Assert.False(state.HasChanges);
        Invoke(page, "ImportDocumentChanged", "edited template");
        Set(page, "ExportDocument", "another export");
        await (Task)Invoke(page, "PopulateImportFromExportAsync")!;
        Assert.Equal("edited template", Get(page, "ImportDocument"));
        Assert.True(state.HasChanges);
        page.Dispose();
        Assert.False(state.HasChanges);
    }

    [Fact]
    public async Task ExplicitClearRemovesPendingDraft()
    {
        var (page, state) = Create();
        Invoke(page, "ImportDocumentChanged", "draft");
        await (Task)Invoke(page, "ClearImport")!;
        Assert.Null(Get(page, "ImportDocument"));
        Assert.False(state.HasChanges);
        page.Dispose();
    }

    private static (ResourceTemplates, UnsavedChangesState) Create()
    {
        var page = new ResourceTemplates();
        var state = new UnsavedChangesState();
        Set(page, "UnsavedChanges", state);
        Invoke(page, "OnInitialized");
        return (page, state);
    }
    private static PropertyInfo Property(string name) => typeof(ResourceTemplates).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static void Set(ResourceTemplates page, string name, object value) => Property(name).SetValue(page, value);
    private static object? Get(ResourceTemplates page, string name) => Property(name).GetValue(page);
    private static object? Invoke(ResourceTemplates page, string name, params object?[] args) => typeof(ResourceTemplates).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, args);
}

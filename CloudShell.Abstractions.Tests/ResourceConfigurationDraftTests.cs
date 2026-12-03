using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Components.Pages.Resources;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceConfigurationDraftTests
{
    [Fact]
    public async Task StorageDraftSurvivesParentParametersAndResetsForNewEditingContext()
    {
        var editor = new UpdateLocalStorageResource();
        var type = typeof(UpdateLocalStorageResource);
        var manager = DispatchProxy.Create<IResourceManager, ResourceManagerProxy>();
        Set("ResourceManager", manager);
        Set("ResourceId", "storage:first");
        Set("Configuration", new ResourceConfigurationContext("storage:first"));
        await Load();
        Assert.Equal("Original name", Get("Name"));
        Set("Name", "Unsaved draft");
        await Load(); // The parent rerenders after a field change or navigation confirmation.
        Assert.Equal("Unsaved draft", Get("Name"));
        Set("Configuration", new ResourceConfigurationContext("storage:first"));
        await Load();
        Assert.Equal("Original name", Get("Name"));
        Set("Name", "Another draft");
        Set("ResourceId", "storage:second");
        await Load();
        Assert.Equal("Original name", Get("Name"));

        PropertyInfo Property(string name) => type.GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        void Set(string name, object value) => Property(name).SetValue(editor, value);
        object? Get(string name) => Property(name).GetValue(editor);
        Task Load() => (Task)type.GetMethod("OnParametersSetAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(editor, null)!;
    }

    public class ResourceManagerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "ListResourceGroupsAsync" => Task.FromResult<IReadOnlyList<ResourceGroup>>([]),
            "ListResourcesAsync" => Task.FromResult<IReadOnlyList<Resource>>([]),
            "GetResourceGroupForResourceAsync" => Task.FromResult<ResourceGroup?>(null),
            "GetResourceAsync" => Task.FromResult<Resource?>(new Resource((string)args![0]!, "Original name", "Storage",
                "Local Storage", "local", ResourceState.Running, [], "1", DateTimeOffset.UtcNow, [])),
            _ => throw new NotSupportedException(method?.Name)
        };
    }
}

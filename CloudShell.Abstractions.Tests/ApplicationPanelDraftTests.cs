using System.Reflection;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Components;
using CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationPanelDraftTests
{
    [Fact]
    public async Task ScalingRefreshPreservesBothDraftsAndSavingOneKeepsOtherDirty()
    {
        var panel = new ContainerApplicationScaling();
        var state = Initialize(panel);
        Set(panel, "RequestedReplicaSlots", 2);
        Set(panel, "Replicas", 5);
        Set(panel, "SessionAffinityCookieName", "draft-cookie");
        Call(panel, "MarkReplicasDirty");
        Call(panel, "MarkRoutingDirty");
        Call(panel, "RefreshDraftFields");
        Assert.Equal(5, Get(panel, "Replicas"));
        Assert.Equal("draft-cookie", Get(panel, "SessionAffinityCookieName"));
        Assert.False(await state.ConfirmNavigationAsync(_ => Task.FromResult(false)));
        // A successful replica save must not discard the separate routing draft.
        Set(panel, "ReplicasDirty", false);
        Call(panel, "RefreshDraftFields");
        Call(panel, "UpdateNavigationState");
        Assert.Equal(2, Get(panel, "Replicas"));
        Assert.Equal("draft-cookie", Get(panel, "SessionAffinityCookieName"));
        Assert.True(state.HasChanges);
        panel.Dispose();
        Assert.False(state.HasChanges);
    }

    [Fact]
    public void DeploymentRefreshPreservesDeliberatelyEmptyImageAndResetsForNewResource()
    {
        var panel = new ApplicationDeployment();
        var state = Initialize(panel);
        Set(panel, "Resource", Resource("app:first"));
        Call(panel, "InitializeDeploymentImage");
        Set(panel, "DeploymentImage", "");
        Set(panel, "DeploymentRequestedReplicas", 7);
        Call(panel, "MarkDirty");
        Call(panel, "InitializeDeploymentImage");
        Assert.Equal("", Get(panel, "DeploymentImage"));
        Assert.Equal(7, Get(panel, "DeploymentRequestedReplicas"));
        Assert.True(state.HasChanges);
        Set(panel, "Resource", Resource("app:second"));
        Call(panel, "InitializeDeploymentImage");
        Assert.False(state.HasChanges);
        Assert.Equal(1, Get(panel, "DeploymentRequestedReplicas"));
        panel.Dispose();
    }

    private static Resource Resource(string id) => new(id, id, "Container application", "Container app",
        "local", ResourceState.Stopped, [], "1", DateTimeOffset.UtcNow, []);
    private static UnsavedChangesState Initialize(object panel)
    {
        var state = new UnsavedChangesState();
        Set(panel, "UnsavedChanges", state);
        Call(panel, "OnInitialized");
        return state;
    }
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Call(object panel, string name) => panel.GetType().GetMethod(name, Flags)!.Invoke(panel, null);
    private static object? Get(object panel, string name) => panel.GetType().GetProperty(name, Flags)!.GetValue(panel);
    private static void Set(object panel, string name, object value)
    {
        var property = panel.GetType().GetProperty(name, Flags);
        if (property is not null) property.SetValue(panel, value);
        else panel.GetType().GetField(name, Flags)!.SetValue(panel, value);
    }
}

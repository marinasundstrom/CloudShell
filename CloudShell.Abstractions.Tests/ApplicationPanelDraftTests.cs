using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Providers;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Components;
using CloudShell.Hosting.ResourceManager;
using CloudShell.ControlPlane.Providers.UI.ContainerApplication.Pages;

namespace CloudShell.Abstractions.Tests;

public sealed class ApplicationPanelDraftTests
{
    [Fact]
    public async Task CapacityWidgetUsesChildInventoryAndKeepsLastSnapshotOnlyForSameApp()
    {
        using var widget = new ContainerCapacityWidget();
        var now = DateTimeOffset.UtcNow;
        var app = Resource("app") with
        {
            TypeId = ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString(),
            Attributes = new Dictionary<string, string> { [ResourceAttributeNames.ContainerReplicas] = "3" }
        };
        Resource Child(int ordinal, ResourceState state) => Resource($"replica-{ordinal}") with
        {
            TypeId = "runtime.container", State = state, ParentResourceId = app.Id,
            Attributes = new Dictionary<string, string>
            {
                [ResourceAttributeNames.RuntimeKind] = "containerReplica",
                [ResourceAttributeNames.RuntimeReplicaOrdinal] = ordinal.ToString()
            }
        };
        var reads = 0;
        var manager = DispatchProxy.Create<IResourceManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)manager).Handler = (_, _) =>
        {
            reads++;
            return Task.FromResult<IReadOnlyList<Resource>>([Child(1, ResourceState.Stopped), Child(2, ResourceState.Running)]);
        };
        var slots = DispatchProxy.Create<IResourceReplicaSlotStateManager, ResourceHealthLoadingTests.ManagerProxy>();
        var fail = false;
        ((ResourceHealthLoadingTests.ManagerProxy)(object)slots).Handler = (_, _) => fail
            ? throw new InvalidOperationException("private diagnostics")
            : Task.FromResult<IReadOnlyList<ResourceReplicaSlotState>>([
                new("app", 1, null, null, null, ResourceReplicaSlotReconciliationStatus.RepairFailed, null, now.AddMinutes(-1)),
                new("app", 1, null, null, null, ResourceReplicaSlotReconciliationStatus.Repaired, null, now)
            ]);
        Set(widget, "ResourceManager", manager);
        Set(widget, "SlotManager", slots);
        Task Load(Resource resource, DateTimeOffset updated)
        {
            var context = new OperationsWorkspaceContext([resource], resource, resource.Id, false, null, updated, r => r.Name);
            widget.GetType().GetProperty("Context")!.SetValue(widget, context);
            return (Task)widget.GetType().GetMethod("OnParametersSetAsync", Flags)!.Invoke(widget, null)!;
        }

        await Load(app, now);
        await Load(app, now);
        Assert.Equal(1, reads);
        object? Field(string name) => widget.GetType().GetField(name, Flags)!.GetValue(widget);
        Assert.Equal(3, Field("Requested"));
        Assert.Equal(2, Field("Assigned"));
        Assert.Equal("1", Field("Running"));
        var snapshot = Field("Snapshot")!;
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<ResourceReplicaSlotState>>(
            snapshot.GetType().GetProperty("Problems")!.GetValue(snapshot)));
        fail = true;
        await Load(app, now.AddSeconds(5));
        Assert.True((bool)Field("Failed")!);
        Assert.Same(snapshot, Field("Snapshot"));
        await Load(app with { Id = "other" }, now.AddSeconds(5));
        Assert.Null(Field("Snapshot"));
    }

    [Fact]
    public void ScalingCountsReportedRunningStatesSeparatelyFromAssignedReplicas()
    {
        using var panel = new ContainerApplicationScaling();
        Set(panel, "RequestedReplicaSlots", 3);
        Set(panel, "MaterializedReplicas", new Resource[] { Resource("missing") with { State = null } });
        Assert.Equal("Not reported", Get(panel, "RunningLabel"));
        Set(panel, "MaterializedReplicas", new Resource[]
        {
            Resource("running") with { State = ResourceState.Running },
            Resource("stopped"),
            Resource("starting") with { State = ResourceState.Starting }
        });
        Assert.Equal("1", Get(panel, "RunningLabel"));
    }

    [Fact]
    public void ScalingCommandsRequireChangesAndValidValuesAndDoNotOverlap()
    {
        using var panel = new ContainerApplicationScaling();
        Initialize(panel);
        Set(panel, "Resource", Resource("app") with { TypeId = ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString() });
        Set(panel, "RequestedReplicaSlots", 3);
        Call(panel, "RefreshDraftFields");
        Assert.False((bool)Get(panel, "CanUpdateRouting")!);
        Assert.False((bool)Get(panel, "CanUpdateReplicaCount")!);
        Set(panel, "Replicas", 0);
        Assert.False((bool)Get(panel, "CanUpdateReplicaCount")!);
        Set(panel, "Replicas", 4);
        Set(panel, "SessionAffinityMode", "Cookie");
        Call(panel, "MarkRoutingDirty");
        Assert.True((bool)Get(panel, "CanUpdateReplicaCount")!);
        Assert.True((bool)Get(panel, "CanUpdateRouting")!);
        Set(panel, "IsUpdatingReplicas", true);
        Assert.False((bool)Get(panel, "CanUpdateRouting")!);
        Set(panel, "IsUpdatingReplicas", false);
        Set(panel, "SessionAffinityDurationSeconds", 0);
        Assert.False((bool)Get(panel, "CanUpdateRouting")!);
        Set(panel, "LoadFailed", true);
        Assert.False((bool)Get(panel, "CanUpdateReplicaCount")!);
    }

    [Fact]
    public async Task ScalingSwitchCancelsPendingReadAndFailedSlotLookupRetainsCurrentDraft()
    {
        using var panel = new ContainerApplicationScaling();
        var state = Initialize(panel);
        var pending = new TaskCompletionSource<Resource?>();
        var app = Resource("second") with { TypeId = ContainerApplicationResourceTypeProvider.ResourceTypeId.ToString() };
        var firstToken = CancellationToken.None;
        var reads = 0;
        var manager = DispatchProxy.Create<IResourceManager, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)manager).Handler = (method, args) =>
        {
            if (method.Name == nameof(IResourceManager.ListResourceChildrenAsync))
                return Task.FromResult<IReadOnlyList<Resource>>([]);
            Assert.Equal(nameof(IResourceManager.GetResourceAsync), method.Name);
            reads++;
            if ((string)args![0]! != "first") return Task.FromResult<Resource?>(app);
            firstToken = (CancellationToken)args[1]!;
            return pending.Task;
        };
        Set(panel, "ResourceManager", manager);
        var slots = DispatchProxy.Create<IResourceReplicaSlotStateManager, ResourceHealthLoadingTests.ManagerProxy>();
        var fail = false;
        ((ResourceHealthLoadingTests.ManagerProxy)(object)slots).Handler = (_, _) =>
            fail ? throw new InvalidOperationException("private diagnostics") : Task.FromResult<IReadOnlyList<ResourceReplicaSlotState>>([]);
        Set(panel, "ReplicaSlotStateManager", slots);
        Task Load(string id)
        {
            panel.GetType().GetProperty("ResourceId")!.SetValue(panel, id);
            return (Task)panel.GetType().GetMethod("OnParametersSetAsync", Flags)!.Invoke(panel, null)!;
        }

        var first = Load("first");
        Assert.True((bool)Get(panel, "IsRefreshing")!);
        await Load("first");
        Assert.Equal(1, reads);
        await Load("second");
        Assert.True(firstToken.IsCancellationRequested);
        pending.SetResult(Resource("first"));
        await first;
        Assert.Same(app, Get(panel, "Resource"));
        Assert.False((bool)Get(panel, "IsRefreshing")!);

        Set(panel, "Replicas", 7);
        Call(panel, "MarkReplicasDirty");
        var current = app;
        app = app with { Version = "2" };
        fail = true;
        await Load("second");
        Assert.True((bool)Get(panel, "LoadFailed")!);
        Assert.Same(current, Get(panel, "Resource"));
        fail = false;
        await Load("second");
        Assert.False((bool)Get(panel, "LoadFailed")!);
        Assert.Same(app, Get(panel, "Resource"));
        Assert.Equal(7, Get(panel, "Replicas"));
        Assert.True(state.HasChanges);
    }

    [Fact]
    public async Task ScalingRefreshPreservesBothDraftsAndSavingOneKeepsOtherDirty()
    {
        var panel = new ContainerApplicationScaling();
        var state = Initialize(panel);
        Set(panel, "RequestedReplicaSlots", 2);
        Set(panel, "Replicas", 5);
        Set(panel, "SessionAffinityMode", "Cookie");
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

    [Fact]
    public void RevertingScalingFieldsRemovesTheWarning()
    {
        var panel = new ContainerApplicationScaling();
        var state = Initialize(panel);
        Set(panel, "RequestedReplicaSlots", 2);
        Call(panel, "RefreshDraftFields");
        Set(panel, "Replicas", 4);
        Call(panel, "MarkReplicasDirty");
        Assert.Equal(new UnsavedFieldChange("Replicas", "2", "4"), state.PendingEditors.Single().Changes.Single());
        Set(panel, "Replicas", 2);
        Call(panel, "MarkReplicasDirty");
        Assert.False(state.HasChanges);
        Set(panel, "SessionAffinityMode", "Cookie");
        Call(panel, "MarkRoutingDirty");
        Assert.True(state.HasChanges);
        Set(panel, "SessionAffinityMode", "None");
        Call(panel, "MarkRoutingDirty");
        Assert.False(state.HasChanges);
        panel.Dispose();
    }

    [Fact]
    public void HostSettingsCompareActualValuesAndDoNotExposeEndpointContents()
    {
        var panel = new CloudShell.Hosting.Components.Pages.Resources.DefaultContainerHostSettingsSection();
        var state = Initialize(panel);
        var settings = new DefaultContainerHostSettings();
        panel.GetType().GetMethod("Apply", Flags)!.Invoke(panel,
            [new DefaultContainerHostSettingsSnapshot(settings, settings, [])]);
        Set(panel, "Endpoint", "");
        Call(panel, "MarkDirty");
        Assert.False(state.HasChanges);
        Set(panel, "Endpoint", "ssh://private-host");
        Call(panel, "MarkDirty");
        Assert.Equal(new UnsavedFieldChange("Host endpoint"), state.PendingEditors.Single().Changes.Single());
        Set(panel, "Endpoint", "");
        Call(panel, "MarkDirty");
        Assert.False(state.HasChanges);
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

using System.Reflection;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Shell;
using CloudShell.Hosting.Components.Operations;
using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class DashboardEditingTests
{
    [Fact]
    public async Task FollowingIdenticalDefaultsIsStillAnUnsavedChangeUntilCommitted()
    {
        await using var state = new Editor();
        state.Set("Shared", new[] { "personal" });
        state.Invoke("UseOrganization");
        Assert.True(state.Dirty);
        state.Invoke("Cancel");
        Assert.False(state.Dirty);
        Assert.Empty(state.Writes);

        state.Invoke("Edit");
        state.Invoke("UseOrganization");
        await state.Save();
        Assert.Equal(nameof(ICloudShellUserSettingsProvider.RemoveSettingAsync), Assert.Single(state.Writes));
        Assert.False(state.Dirty);
    }

    [Fact]
    public async Task EditingThePreviewKeepsAPersonalLayoutAndFailedSaveRetainsDraft()
    {
        await using var state = new Editor();
        state.Invoke("UseOrganization");
        state.Invoke("AddWidget", "logs");
        state.Write = Task.FromException(new IOException("sensitive exception details"));
        await state.Save();
        Assert.True(state.Dirty);
        Assert.Equal(new[] { "shared", "logs" }, state.Visible);
        Assert.DoesNotContain("sensitive", state.Field<string>("Message"));
        state.Write = Task.CompletedTask;
        await state.Save();
        Assert.Equal(2, state.Writes.Count);
        Assert.All(state.Writes, w => Assert.Equal(nameof(ICloudShellUserSettingsProvider.SetSettingAsync), w));
        Assert.False(state.Dirty);
    }

    [Fact]
    public async Task PendingSaveCannotMutateTheDraftOrOverwriteAnotherScope()
    {
        await using var state = new Editor();
        var pending = new TaskCompletionSource();
        state.Write = pending.Task;
        state.Invoke("AddWidget", "logs");
        var save = state.Save();
        state.Invoke("RemoveWidget", "personal");
        state.Invoke("Move", "logs", -1);
        state.Invoke("UseOrganization");
        state.Invoke("Cancel");
        await state.Save();
        Assert.Single(state.Writes);
        Assert.Equal(new[] { "personal", "logs" }, state.Visible);
        state.Set("Version", 2);
        state.Set("Saved", new[] { "other" });
        pending.SetResult();
        await save;
        Assert.Equal("other", Assert.Single(state.Field<string[]>("Saved")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishingHonorsPermissionAndLeavesPersonalLayoutsIntact(bool allowed)
    {
        await using var state = new Editor();
        state.Set("Authorization", Proxy<ICloudShellAuthorizationService>(_ => allowed));
        state.Set("Organization", Proxy<IOrganizationDashboardSettings>(m =>
        {
            state.Writes.Add(m.Name);
            return Task.CompletedTask;
        }));
        state.Invoke("AddWidget", "logs");
        await (Task)state.Invoke("SaveOrganizationAsync")!;
        Assert.Equal(allowed ? 1 : 0, state.Writes.Count);
        Assert.Equal(allowed ? new[] { "personal", "logs" } : new[] { "shared" }, state.Field<string[]>("Shared"));
        state.Invoke("Cancel");
        Assert.Equal("personal", Assert.Single(state.Visible));
    }

    private static T Proxy<T>(Func<MethodInfo, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, ResourceHealthLoadingTests.ManagerProxy>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)proxy).Handler = (method, _) => handler(method);
        return proxy;
    }

    private sealed class Editor : IAsyncDisposable
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly OperationsDashboard dashboard = new();
        public List<string> Writes { get; } = [];
        public Task Write { get; set; } = Task.CompletedTask;
        public List<string> Visible => Field<List<string>>("Visible");
        public bool Dirty => (bool)typeof(OperationsDashboard).GetProperty("Dirty", Flags)!.GetValue(dashboard)!;
        public Editor()
        {
            Set("Key", "test");
            Set("SharedAvailable", true);
            Set("HasPersonalLayout", true);
            Set("Saved", new[] { "personal" });
            Set("Shared", new[] { "shared" });
            Visible.Add("personal");
            Set("Settings", Proxy<ICloudShellUserSettingsProvider>(m => { Writes.Add(m.Name); return Write; }));
            Invoke("Edit");
        }
        public void Set(string name, object value)
        {
            if (typeof(OperationsDashboard).GetField(name, Flags) is { } field) field.SetValue(dashboard, value);
            else typeof(OperationsDashboard).GetProperty(name, Flags)!.SetValue(dashboard, value);
        }
        public T Field<T>(string name) => (T)typeof(OperationsDashboard).GetField(name, Flags)!.GetValue(dashboard)!;
        public object? Invoke(string method, params object[] args) =>
            typeof(OperationsDashboard).GetMethod(method, Flags)!.Invoke(dashboard, args);
        public Task Save() => (Task)Invoke("SaveAsync")!;
        public ValueTask DisposeAsync() => dashboard.DisposeAsync();
    }
}

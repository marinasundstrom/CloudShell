using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class OperationsInventoryTreeTests
{
    [Fact]
    public void LongIdentifiersCanWrapBetweenWordsWithoutChangingTheirText()
    {
        const string name = "InternationalFulfillmentWarehouseReservationServiceEuropeWest-01";
        var parts = OperationsInventoryTree.NameParts(name).ToArray();
        Assert.Equal(["International", "Fulfillment", "Warehouse", "Reservation", "Service", "Europe", "West-01"], parts);
        Assert.Equal(name, string.Concat(parts));
        Assert.Single(OperationsInventoryTree.NameParts("SQL Server"));
    }

    [Fact]
    public async Task InventoryBatchesDirectMembershipAndAsksManagerForInheritedAndConflictingGroups()
    {
        using var lifetime = new CancellationTokenSource();
        var manager = DispatchProxy.Create<IResourceManager, ResourceHealthLoadingTests.ManagerProxy>();
        ResourceGroup group = new("data", "Data", "", ["ROOT", "conflict", "outside"]);
        ResourceGroup other = new("other", "Other", "", ["child", "conflict"]);
        var calls = new List<string>();
        ((ResourceHealthLoadingTests.ManagerProxy)(object)manager).Handler = (method, args) =>
        {
            Assert.Equal(lifetime.Token, args![^1]);
            if (method.Name == nameof(IResourceManager.ListResourceGroupsAsync))
            {
                calls.Add("list");
                return Task.FromResult<IReadOnlyList<ResourceGroup>>([group, other]);
            }
            Assert.Equal(nameof(IResourceManager.GetResourceGroupForResourceAsync), method.Name);
            calls.Add((string)args[0]!);
            return Task.FromResult<ResourceGroup?>(group);
        };
        Resource[] resources = [Item("root"), Item("child", "root"), Item("inherited", "root"),
            Item("conflict"), ..Enumerable.Range(1, 80).Select(i => Item($"ungrouped-{i}"))];

        var lookup = await ResourceManagerUiAccess.LoadInventoryGroupsAsync(manager, resources, lifetime.Token);

        Assert.Equal(new[] { "list", "inherited", "conflict" }, calls);
        Assert.Equal(4, lookup.Count);
        Assert.Same(group, lookup["root"]);
        Assert.Same(other, lookup["child"]);
        Assert.Same(group, lookup["inherited"]);
        Assert.Same(group, lookup["conflict"]);
    }

    [Theory]
    [InlineData("Fulfillment API / replica 3", " 3")]
    [InlineData("Warehouse-01", "-01")]
    [InlineData("Orders_23", "_23")]
    [InlineData("worker4", "4")]
    [InlineData("node.123456", ".123456")]
    [InlineData("123", "")]
    [InlineData("warehouse-1234567", "")]
    [InlineData("worker4-stage", "")]
    [InlineData("", "")]
    public void CompactNamesPreserveShortNumericSuffixes(string name, string suffix) =>
        Assert.Equal(suffix, name[OperationsInventoryTree.NumberSuffixStart(name)..]);

    [Fact]
    public void ChildrenFollowParentAndCollapseDoesNotHideUnrelatedResources()
    {
        Resource[] resources = [Item("child", "parent"), Item("other"), Item("parent")];
        var rows = OperationsInventoryTree.Create(resources, new HashSet<string>(), "", r => r.Name);
        Assert.Equal(new[] { "other", "parent", "child" }, rows.Select(r => r.Resource.Id));
        Assert.Equal(1, rows.Last().Depth);
        Assert.Equal(1, rows[1].ChildCount);
        rows = OperationsInventoryTree.Create(resources, new HashSet<string> { "parent" }, "", r => r.Name);
        Assert.Equal(new[] { "other", "parent" }, rows.Select(r => r.Resource.Id));
    }

    [Fact]
    public void FilterRevealsMatchingDescendantAndItsAncestors()
    {
        Resource[] resources = [Item("root"), Item("middle", "root"), Item("needle", "middle"), Item("unrelated", "root")];
        var rows = OperationsInventoryTree.Create(resources, new HashSet<string> { "root", "middle" }, "needle", r => r.Name);
        Assert.Equal(new[] { "root", "middle", "needle" }, rows.Select(r => r.Resource.Id));
        Assert.All(rows, row => Assert.True(row.Expanded));
    }

    [Fact]
    public void SearchCountsOnlyMatchesAndKeepsContextParentsVisible()
    {
        Resource[] resources = [Item("root"), Item("child", "root"), Item("other")];
        string Label(Resource resource) => resource.Id == "child" ? "Orders replica 3" : resource.Name;

        var matches = OperationsInventoryTree.Matches(resources, " REPLICA 3 ", Label);
        Assert.NotNull(matches);
        Assert.Equal("child", Assert.Single(matches));
        var collapsed = new HashSet<string>();
        var rows = OperationsInventoryTree.CreateRows(resources, collapsed, matches, Label);
        Assert.Equal(new[] { "root", "child" }, rows.Select(row => row.Resource.Id));
        collapsed.Add("root");
        var parent = Assert.Single(OperationsInventoryTree.CreateRows(resources, collapsed, matches, Label));
        Assert.False(parent.Expanded);
        Assert.Equal(1, parent.ChildCount);
        Assert.Equal("child", Assert.Single(matches));
        Assert.Empty(OperationsInventoryTree.Matches(resources, "missing", Label)!);
        Assert.Null(OperationsInventoryTree.Matches(resources, "  ", Label));
    }

    [Fact]
    public void MissingParentDoesNotExposeHiddenResourceOrHideVisibleChild()
    {
        var rows = OperationsInventoryTree.Create([Item("child", "hidden")], new HashSet<string>(), "", r => r.Name);
        Assert.Equal("child", Assert.Single(rows).Resource.Id);
        Assert.Equal(0, rows[0].Depth);
    }

    [Fact]
    public void CyclesRenderEachVisibleResourceOnce()
    {
        var rows = OperationsInventoryTree.Create([Item("a", "b"), Item("b", "a")], new HashSet<string>(), "", r => r.Name);
        Assert.Equal(2, rows.Count);
        Assert.Equal(2, rows.Select(row => row.Resource.Id).Distinct().Count());
    }

    [Fact]
    public void AncestorsRevealOnlyVisibleParentsAndStopAtCycles()
    {
        var resources = new[] { Item("root"), Item("middle", "root"), Item("child", "middle"), Item("orphan", "hidden") };
        Assert.Equal(new[] { "middle", "root" }, OperationsInventoryTree.Ancestors(resources, "child").Order());
        Assert.Empty(OperationsInventoryTree.Ancestors(resources, "orphan"));
        Assert.Equal(new[] { "b" }, OperationsInventoryTree.Ancestors([Item("a", "b"), Item("b", "a")], "a"));
    }

    private static Resource Item(string id, string? parent = null) => new(
        id, id, "Test", "Test", "local", ResourceState.Running, [], "1", DateTimeOffset.UnixEpoch, [], ParentResourceId: parent);
}

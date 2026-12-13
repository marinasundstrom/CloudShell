using CloudShell.Hosting.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceRelationshipLayoutTests
{
    [Fact]
    public void DirectDependenciesDoNotPassBehindAnotherResource()
    {
        var positions = ResourceRelationshipLayout.Arrange(["tunnel", "first", "second"], "tunnel");
        Assert.Equal(positions["first"].X, positions["second"].X);
        Assert.NotEqual(positions["first"].Y, positions["second"].Y);
        AssertEdgeAvoidsCards(positions, "tunnel", "first");
        AssertEdgeAvoidsCards(positions, "tunnel", "second");
    }

    [Fact]
    public void ParallelAndIncomingConnectionsHaveSeparateOrderedArrowheads()
    {
        var positions = ResourceRelationshipLayout.Arrange(["app", "first", "second"], "app");
        var routes = ResourceRelationshipLayout.ConnectAll(positions,
            [("second", "app", "Dependency"), ("APP", "first", "Owner"), ("first", "app", "Parent")]);

        Assert.True(routes[1].Y1 < routes[2].Y2);
        Assert.True(routes[2].Y2 < routes[0].Y2);
        Assert.True(routes[1].Y2 < routes[2].Y1);
        Assert.Equal(positions["second"].Y + ResourceRelationshipLayout.NodeHeight / 2, routes[0].Y1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("resource-7")]
    public void DenseNeighborhoodEdgesStayOutsideCards(string? selected)
    {
        var ids = Enumerable.Range(0, 24).Select(index => $"resource-{index}").ToArray();
        var positions = ResourceRelationshipLayout.Arrange(ids, selected);
        foreach (var from in ids)
        foreach (var to in ids.Where(id => id != from))
            AssertEdgeAvoidsCards(positions, from, to);
        Assert.True(positions.Values.Max(position => position.X) + ResourceRelationshipLayout.NodeWidth <= 540);
    }

    [Fact]
    public void SelectionIsCaseInsensitiveAndRemainsVisibleAtTheTop()
    {
        var positions = ResourceRelationshipLayout.Arrange(["other", "SELECTED", "third"], "selected");
        Assert.Equal(0, positions["selected"].Column);
        Assert.Equal(24, positions["selected"].Y);
        Assert.Equal(1, positions["other"].Column);
    }

    private static void AssertEdgeAvoidsCards(IReadOnlyDictionary<string, ResourceRelationshipLayout.Position> positions,
        string from, string to)
    {
        var route = ResourceRelationshipLayout.Connect(positions[from], positions[to]);
        for (var sample = 1; sample < 100; sample++)
        {
            var t = sample / 100d;
            var u = 1 - t;
            var x = u * u * u * route.X1 + 3 * u * u * t * route.BendX + 3 * u * t * t * route.BendX + t * t * t * route.X2;
            var y = u * u * u * route.Y1 + 3 * u * u * t * route.Y1 + 3 * u * t * t * route.Y2 + t * t * t * route.Y2;
            Assert.DoesNotContain(positions.Values, card => x > card.X + .001 && x < card.X + ResourceRelationshipLayout.NodeWidth - .001 &&
                y > card.Y + .001 && y < card.Y + ResourceRelationshipLayout.NodeHeight - .001);
        }
    }
}

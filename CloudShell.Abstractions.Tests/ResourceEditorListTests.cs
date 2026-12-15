using CloudShell.Components;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceEditorListTests
{
    private sealed class Draft(string name)
    {
        public string Name { get; set; } = name;
    }

    [Fact]
    public void SearchKeepsRenamedDraftVisibleUntilRefresh()
    {
        var state = new ResourceEditorListState<Draft>();
        Draft[] drafts = [new("Orders"), new("Shipping")];
        state.Filter(" ORD ");
        Assert.Same(drafts[0], Assert.Single(state.Select(drafts, row => row.Name)));
        drafts[0].Name = "Payments";
        Assert.Same(drafts[0], Assert.Single(state.Select(drafts, row => row.Name)));
        state.Refresh();
        Assert.Empty(state.Select(drafts, row => row.Name));
        state.Filter(null);
        Assert.Equal("Payments", state.Select(drafts, row => row.Name)[0].Name);
    }

    [Fact]
    public void RevealClearsFilterAndRemovingLastPageMovesBack()
    {
        var state = new ResourceEditorListState<Draft>();
        var drafts = Enumerable.Range(1, 12).Select(i => new Draft($"Key {i}")).ToList();
        state.Filter("Key 2");
        state.Reveal(11);
        Assert.Empty(state.Search);
        Assert.Equal(10, state.Start);
        drafts.RemoveRange(10, 2);
        Assert.Equal(10, state.Select(drafts, row => row.Name).Count);
        Assert.Equal(5, state.Start);
    }

    [Fact]
    public void CertificateSearchResetsPageAndMatchesEachVersion()
    {
        var state = new ResourceEditorListState<Draft>(1);
        Draft[] drafts = [new("Gateway"), new("Gateway"), new("Other")];
        state.Reveal(2);
        state.Filter("gateway");
        Assert.Equal(0, state.Start);
        Assert.Equal(2, state.Select(drafts, row => row.Name).Count);
        Assert.Same(drafts[1], Assert.Single(state.Select(drafts[1..], row => row.Name)));
    }
}

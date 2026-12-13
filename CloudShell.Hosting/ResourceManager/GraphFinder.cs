namespace CloudShell.Hosting.ResourceManager;

public interface IGraphNode
{
    string Id { get; }
    string Label { get; }
    string Type { get; }
    string? DetailUrl { get; }
}

public sealed record GraphSearchBookmark(string Search, string? MatchId, bool IncludeImplicitResources = false);

/// <summary>Tracks the current graph match by identity across layer and data changes.</summary>
public sealed class GraphFinder
{
    private Func<string, IReadOnlyList<IGraphNode>> find = _ => [];
    private IReadOnlyList<IGraphNode> matches = [];

    public string Search { get; private set; } = string.Empty;
    public int MatchIndex { get; private set; }
    public int Count => matches.Count;
    public IGraphNode? Match => matches.ElementAtOrDefault(MatchIndex);

    public bool Refresh(Func<string, IReadOnlyList<IGraphNode>> search, bool empty)
    {
        var previousId = Match?.Id;
        find = search;
        return Restore(new(empty ? string.Empty : Search, previousId));
    }

    // A linked resource stays pinned by ID across refreshes. The next edit uses
    // normal text search, even if the linked resource is no longer visible.
    internal bool RefreshTarget(Func<string, IReadOnlyList<IGraphNode>> search, IGraphNode? target, string requestedId)
    {
        var changed = Match?.Id != target?.Id;
        find = search;
        Search = target?.Label ?? requestedId;
        matches = target is null ? [] : [target];
        MatchIndex = 0;
        return changed;
    }

    public bool Restore(GraphSearchBookmark bookmark)
    {
        var previousId = bookmark.MatchId;
        SetSearch(bookmark.Search);
        if (previousId is null) return Match is not null;
        for (var i = 0; i < Count; i++)
        {
            if (matches[i].Id != previousId) continue;
            MatchIndex = i;
            return false;
        }
        return true;
    }

    public void SetSearch(string? value)
    {
        Search = value ?? string.Empty;
        matches = string.IsNullOrWhiteSpace(Search) ? [] : find(Search);
        MatchIndex = 0;
    }

    public void Move(int step)
    {
        if (Count > 0) MatchIndex = (MatchIndex + step + Count) % Count;
    }
}

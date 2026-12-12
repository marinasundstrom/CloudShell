namespace CloudShell.Components;

/// <summary>Tracks the visible part of a draft collection without removing hidden entries from the save model.</summary>
public sealed class ResourceEditorListState<TItem> where TItem : class
{
    private HashSet<TItem>? matches;

    public ResourceEditorListState(int pageSize = 5)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageSize);
        PageSize = pageSize;
    }

    public int PageSize { get; }
    public int Start { get; private set; }
    public string Search { get; private set; } = "";

    public void Filter(string? search)
    {
        Search = search ?? "";
        Start = 0;
        matches = null;
    }

    /// <summary>Show a newly added or invalid entry, even when excluded by the current search.</summary>
    public void Reveal(int index)
    {
        Filter(null);
        Start = Math.Max(0, index) / PageSize * PageSize;
    }

    /// <summary>Reapply the current query after replacing the draft objects.</summary>
    public void Refresh() => matches = null;

    public IReadOnlyList<TItem> Select(IReadOnlyList<TItem> items, Func<TItem, string?> name)
    {
        var query = Search.Trim();
        if (query.Length > 0)
        {
            // Keep a match visible while its name is being edited.
            matches ??= new HashSet<TItem>(items.Where(item =>
                name(item)?.Contains(query, StringComparison.OrdinalIgnoreCase) == true), ReferenceEqualityComparer.Instance);
            matches.IntersectWith(items);
            items = items.Where(matches.Contains).ToArray();
        }
        Start = Math.Min(Start, Math.Max(0, items.Count - 1) / PageSize * PageSize);
        return items;
    }

    internal void Move(int direction) => Start = Math.Max(0, Start + direction * PageSize);
}

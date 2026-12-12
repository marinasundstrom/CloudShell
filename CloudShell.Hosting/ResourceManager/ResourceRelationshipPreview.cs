using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Hosting.ResourceManager;

internal static class ResourceRelationshipPreview
{
    internal const int SystemLimit = 24;
    internal const int PageSize = 3;

    internal static IEnumerable<(string From, string To, string Kind)> Connections(
        IReadOnlyDictionary<string, Resource> visible, string? selectedId)
    {
        foreach (var resource in visible.Values)
        foreach (var (id, kind) in References(resource))
        {
            if (!visible.TryGetValue(id, out var target) || target.Id == resource.Id) continue;
            if (selectedId is not null && !SameId(selectedId, resource.Id) && !SameId(selectedId, target.Id)) continue;
            yield return (resource.Id, target.Id, kind);
        }
    }

    private static IEnumerable<(string Id, string Kind)> References(Resource resource)
    {
        foreach (var id in resource.DependsOn) yield return (id, "Dependency");
        if (resource.ParentResourceId is { } parent) yield return (parent, "Parent");
        if (resource.OwnerResourceId is { } owner) yield return (owner, "Owner");
    }

    // The system preview adds both ends of a connection together. Isolated
    // resources remain available in inventory and in the full graph.
    internal static (Resource[] Nodes, int Total) Select(IReadOnlyList<Resource> resources, string? selectedId)
    {
        var visible = resources.DistinctBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        var connected = new HashSet<string>();
        var preview = new Dictionary<string, Resource>();
        foreach (var (from, to, _) in Connections(visible, selectedId))
        {
            connected.Add(from);
            connected.Add(to);
            if (selectedId is not null) continue;
            var missing = (preview.ContainsKey(from) ? 0 : 1) + (preview.ContainsKey(to) ? 0 : 1);
            if (preview.Count + missing > SystemLimit) continue;
            preview.TryAdd(from, visible[from]);
            preview.TryAdd(to, visible[to]);
        }

        if (selectedId is null) return (preview.Values.ToArray(), connected.Count);
        var peers = visible.Values.Where(r => !SameId(r.Id, selectedId) && connected.Contains(r.Id)).ToArray();
        return (peers, peers.Length);
    }

    private static bool SameId(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

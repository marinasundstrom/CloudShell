using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Hosting.ResourceManager;

internal static class ResourceRelationshipPreview
{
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

    internal static Dictionary<string, Resource> VisibleResources(IReadOnlyList<Resource> resources) =>
        resources.DistinctBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);

    internal static Resource[] RelatedResources(IReadOnlyList<Resource> resources, string selectedId)
    {
        var visible = VisibleResources(resources);
        var peers = Connections(visible, selectedId)
            .Select(edge => SameId(edge.From, selectedId) ? edge.To : edge.From)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return visible.Values.Where(r => peers.Contains(r.Id)).ToArray();
    }

    private static bool SameId(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

using CloudShell.Abstractions.ResourceManager;
using CloudShell.Components;

namespace CloudShell.Hosting.ResourceManager;

internal static class ResourceEndpointDisplay
{
    public static IReadOnlyList<ResourceEndpointNetworkMapping> GetDistinctMappings(Resource resource) =>
        resource.ResourceEndpointNetworkMappings
            .Where(mapping => !string.IsNullOrWhiteSpace(mapping.Address))
            .DistinctBy(mapping => (mapping.Target.ResourceId, mapping.Target.EndpointName, mapping.SourceEndpointName, mapping.NetworkResourceId, mapping.Address))
            .ToArray();

    internal static string? PreviewAddress(string? address)
    {
        if (address is not { Length: > 56 } || !Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)) return null;

        // Preserve the advertised authority verbatim, including an explicit default port.
        var separator = address.IndexOf("://", StringComparison.Ordinal);
        if (separator != uri.Scheme.Length) return null;
        var start = separator + 3;
        var path = address.IndexOfAny(['/', '?', '#', '\\'], start);
        if (path <= start || address[path] == '\\' || address.Length - path < 12) return null;
        return address[..(path + 1)] + "…";
    }

    public static IReadOnlyDictionary<string, string> GetAddressPreviews(IReadOnlyList<ResourceEndpointNetworkMapping> mappings)
    {
        var addresses = mappings.Select(mapping => mapping.Address).ToHashSet(StringComparer.Ordinal);
        var previews = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in addresses.GroupBy(PreviewAddress, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Key is null) continue;
            if (group.Count() == 1)
            {
                if (!addresses.Contains(group.Key)) previews[group.First()] = group.Key;
                continue;
            }

            // Compare across pages. Keep the final segment only when it identifies a single address.
            foreach (var candidates in group.GroupBy(TailPreview, StringComparer.OrdinalIgnoreCase))
            {
                if (candidates.Key is { } label && candidates.Count() == 1 && !addresses.Contains(label))
                    previews[candidates.First()] = label;
            }
        }
        return previews;
    }

    private static string? TailPreview(string address)
    {
        var prefix = PreviewAddress(address);
        if (prefix is null || !prefix.EndsWith("/…", StringComparison.Ordinal)) return null;
        var end = address.IndexOfAny(['?', '#']);
        var path = end < 0 ? address : address[..end];
        var slash = path.LastIndexOf('/');
        if (slash < prefix.Length || slash == path.Length - 1) return null;
        var label = prefix + path[slash..];
        return label.Length + 8 < address.Length ? label : null;
    }

    public static string? GetPreferredEndpointText(
        Resource resource,
        IReadOnlyList<Resource> relatedResources)
    {
        var nameMapping = relatedResources
            .Where(ResourceNameMappingDisplay.IsNameMappingResource)
            .Where(mapping => ResourceNameMappingDisplay.TargetsResource(mapping, resource.Id))
            .Select(mapping => new
            {
                Mapping = mapping,
                Address = GetNameMappingEndpointAddress(mapping, relatedResources)
            })
            .Where(mapping => !string.IsNullOrWhiteSpace(mapping.Address))
            .OrderBy(mapping => ResourceNameMappingDisplay.GetHostName(mapping.Mapping), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (nameMapping is not null)
        {
            return ResourceNameMappingDisplay.GetHostName(nameMapping.Mapping);
        }

        return string.Equals(resource.PrimaryEndpoint, "none", StringComparison.OrdinalIgnoreCase)
            ? null
            : resource.PrimaryEndpoint;
    }

    private static string? GetNameMappingEndpointAddress(
        Resource mapping,
        IReadOnlyList<Resource> relatedResources)
    {
        var targetResourceId = ResourceNameMappingDisplay.GetTargetResourceId(mapping);
        var target = string.IsNullOrWhiteSpace(targetResourceId)
            ? null
            : relatedResources.FirstOrDefault(resource =>
                string.Equals(resource.Id, targetResourceId, StringComparison.OrdinalIgnoreCase));

        return ResourceNameMappingDisplay.GetMappedEndpointAddress(mapping, target);
    }
}

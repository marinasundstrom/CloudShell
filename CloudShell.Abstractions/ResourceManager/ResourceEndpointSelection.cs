namespace CloudShell.Abstractions.ResourceManager;

/// <summary>Selects one observed topology mapping without changing the target endpoint identity.</summary>
public sealed record ResourceEndpointSelection(
    ResourceEndpointReference Target,
    string NetworkResourceId,
    string MappingId);

public enum ResourceEndpointSelectionStatus
{
    Resolved,
    Unavailable,
    Ambiguous,
    Invalid
}

public sealed record ResourceEndpointSelectionResult(
    ResourceEndpointSelectionStatus Status,
    ResourceEndpointNetworkMapping? Mapping = null,
    string? Reason = null);

/// <summary>
/// Resolves only the requested mapping. Callers must supply current observations,
/// withdrawing disconnected mappings rather than retaining stale addresses.
/// </summary>
public static class ResourceEndpointSelectionResolver
{
    public static ResourceEndpointSelectionResult Resolve(
        ResourceEndpointSelection selection,
        IEnumerable<ResourceEndpointNetworkMapping> observations)
    {
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(observations);

        if (selection.Target is null ||
            string.IsNullOrWhiteSpace(selection.Target.ResourceId) ||
            string.IsNullOrWhiteSpace(selection.Target.EndpointName) ||
            string.IsNullOrWhiteSpace(selection.NetworkResourceId) ||
            string.IsNullOrWhiteSpace(selection.MappingId))
        {
            return new(ResourceEndpointSelectionStatus.Invalid,
                Reason: "An endpoint selection requires a target, network, and mapping ID.");
        }

        var matches = observations.Where(mapping =>
            Equal(mapping.Id, selection.MappingId) &&
            Equal(mapping.NetworkResourceId, selection.NetworkResourceId) &&
            Equal(mapping.Target.ResourceId, selection.Target.ResourceId) &&
            Equal(mapping.Target.EndpointName, selection.Target.EndpointName)).Take(2).ToArray();

        if (matches.Length == 0)
        {
            return new(ResourceEndpointSelectionStatus.Unavailable,
                Reason: "The selected endpoint mapping has no current observation.");
        }

        if (matches.Length != 1)
        {
            return new(ResourceEndpointSelectionStatus.Ambiguous,
                Reason: "The selected endpoint mapping has conflicting observations.");
        }

        var match = matches[0];
        if (!Uri.TryCreate(match.Address, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(address.UserInfo) ||
            !string.IsNullOrEmpty(address.Query) ||
            !string.IsNullOrEmpty(address.Fragment))
        {
            return new(ResourceEndpointSelectionStatus.Invalid,
                Reason: "HTTP discovery requires an absolute HTTP(S) address without credentials, query, or fragment.");
        }

        return new(ResourceEndpointSelectionStatus.Resolved, match);
    }

    private static bool Equal(string? left, string? right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>Provider-owned current observations; disconnected mappings must be omitted.</summary>
public interface IResourceEndpointMappingObservationSource
{
    IReadOnlyList<ResourceEndpointNetworkMapping> GetEndpointMappings();
}

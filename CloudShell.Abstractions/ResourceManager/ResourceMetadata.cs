using System.Collections.ObjectModel;

namespace CloudShell.Abstractions.ResourceManager;

public static class ResourceTags
{
    public static KeyValuePair<string, string> Parse(string text) => CloudShell.ResourceModel.ResourceTagValues.Parse(text);
    public static IReadOnlyDictionary<string, string> FromTags(IEnumerable<string> tags) => CloudShell.ResourceModel.ResourceTagValues.FromTags(tags);

    public static string Format(string key, string value) => string.IsNullOrEmpty(value) ? key : $"{key}: {value}";

    public static IReadOnlyDictionary<string, string> Empty => CloudShell.ResourceModel.ResourceTagValues.Empty;
    public static IReadOnlyDictionary<string, string> Validate(IReadOnlyDictionary<string, string> tags) => CloudShell.ResourceModel.ResourceTagValues.Validate(tags);
}

/// <summary>Read-only projection of authoritative resource properties.</summary>
public static class ResourceSystemLabels
{
    public static IReadOnlyDictionary<string, string> Create(Resource resource, string? groupId = null)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Provider labels cannot override CloudShell's reserved namespace.
        foreach (var item in resource.SystemLabels ?? ResourceTags.Empty)
            if (!item.Key.StartsWith("cloudshell.", StringComparison.OrdinalIgnoreCase) &&
                !item.Key.StartsWith("cloudshell/", StringComparison.OrdinalIgnoreCase) && item.Key.Contains('/'))
                labels[item.Key] = item.Value;
        labels["cloudshell.resource.id"] = resource.Id;
        labels["cloudshell.resource.name"] = resource.Name;
        labels["cloudshell.resource.type"] = resource.EffectiveTypeId;
        labels["cloudshell.resource.provider"] = resource.Provider;
        if (groupId is not null) labels["cloudshell.resource.group"] = groupId;
        if (resource.OwnerResourceId is not null) labels["cloudshell.resource.owner"] = resource.OwnerResourceId;
        if (resource.ParentResourceId is not null) labels["cloudshell.resource.parent"] = resource.ParentResourceId;
        return new ReadOnlyDictionary<string, string>(labels);
    }

    public static bool Matches(Resource resource, string filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        var text = filter.Trim();
        var tags = text.StartsWith("tag:", StringComparison.OrdinalIgnoreCase);
        var system = text.StartsWith("system:", StringComparison.OrdinalIgnoreCase);
        if (!tags && !system)
        {
            if (resource.EffectiveDisplayName.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                resource.Kind.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                resource.ResourceTags.Any(item => ResourceTags.Format(item.Key, item.Value).Contains(text, StringComparison.OrdinalIgnoreCase))) return true;
            if (!text.Contains(':')) return false;
            var parts = text.Split(':', 2, StringSplitOptions.TrimEntries);
            return resource.ResourceTags.Any(item => string.Equals(item.Key, parts[0], StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.Value, parts[1], StringComparison.OrdinalIgnoreCase));
        }
        var expression = text[(text.IndexOf(':') + 1)..];
        var pair = expression.Split(expression.Contains('=') ? '=' : ':', 2, StringSplitOptions.TrimEntries);
        return (tags ? resource.ResourceTags : resource.ResourceSystemLabels).Any(item =>
            string.Equals(item.Key, pair[0], StringComparison.OrdinalIgnoreCase) &&
            (pair.Length == 1 || string.Equals(item.Value, pair[1], StringComparison.OrdinalIgnoreCase)));
    }
}

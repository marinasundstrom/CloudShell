using System.Collections.ObjectModel;

namespace CloudShell.ResourceModel;

/// <summary>Resource-specific organizational metadata. Never use tags for authorization.</summary>
public static class ResourceTagValues
{
    /// <summary>A standalone tag is represented by its name and an empty value.</summary>
    public static KeyValuePair<string, string> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var separator = text.IndexOf(':');
        var key = (separator < 0 ? text : text[..separator]).Trim();
        var value = separator < 0 ? string.Empty : text[(separator + 1)..].Trim();
        Validate(new Dictionary<string, string> { [key] = value });
        return new(key, value);
    }

    public static IReadOnlyDictionary<string, string> FromTags(IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var text in tags)
        {
            var tag = Parse(text);
            if (!result.TryAdd(tag.Key, tag.Value)) throw new ArgumentException("Tag keys must be unique, ignoring case.");
        }
        return Validate(result);
    }

    public static IReadOnlyDictionary<string, string> Empty { get; } =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());

    public static IReadOnlyDictionary<string, string> Validate(IReadOnlyDictionary<string, string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        if (tags.Count > 64) throw new ArgumentException("A resource can have at most 64 tags.");
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in tags)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || key != key.Trim() ||
                key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_' and not '.' and not '/') ||
                key.StartsWith("cloudshell.", StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith("cloudshell/", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Tag keys must be 1–128 letters, digits, dots, slashes, underscores or hyphens, outside the reserved cloudshell namespace.");
            if (value is null || value.Length > 256 || value.Any(char.IsControl))
                throw new ArgumentException("Tag values must be at most 256 characters without control characters.");
            if (!result.TryAdd(key, value)) throw new ArgumentException("Tag keys must be unique, ignoring case.");
        }
        return new ReadOnlyDictionary<string, string>(result);
    }
}

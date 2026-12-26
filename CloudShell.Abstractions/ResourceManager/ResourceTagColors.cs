namespace CloudShell.Abstractions.ResourceManager;

/// <summary>Environment-wide presentation overrides for normalized user tags.</summary>
public interface IResourceTagColorManager
{
    Task<IReadOnlyDictionary<string, string>> GetAsync(CancellationToken cancellationToken = default);
    Task<bool> CanConfigureAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
    Task SetAsync(ResourceTagColorUpdate update, CancellationToken cancellationToken = default);
}

public sealed record ResourceTagColorUpdate(string Tag, string? Color);

public static class ResourceTagColors
{
    public static IReadOnlyList<string> Palette { get; } = Array.AsReadOnly(new[] { "blue", "teal", "green", "amber", "orange", "rose", "purple", "gray" });
    public static string Identity(string key, string value) => ResourceTags.Format(key, value).ToLowerInvariant();
    public static string Normalize(string tag)
    {
        var parsed = ResourceTags.Parse(tag);
        return Identity(parsed.Key, parsed.Value);
    }
    public static string Default(string key, string value)
    {
        uint hash = 2166136261;
        foreach (var character in Identity(key, value)) hash = unchecked((hash ^ character) * 16777619);
        return Palette[(int)(hash % (uint)(Palette.Count - 1))];
    }
    public static void ValidateColor(string? color)
    {
        if (color is not null && !Palette.Contains(color)) throw new ArgumentException("Select a supported tag color or Automatic.");
    }
}

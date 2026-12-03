namespace CloudShell.Configuration;

/// <summary>Checked-in, host-wide environment presentation and non-secret extension settings.</summary>
public sealed class CloudShellEnvironmentOptions
{
    public const string SectionName = "CloudShell:Environment";
    public string? DisplayName { get; set; }
    public CloudShellEnvironmentTheme Theme { get; set; } = new();
    public Dictionary<string, string> Settings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Theme);
        ArgumentNullException.ThrowIfNull(Settings);
        Theme.Validate();
        foreach (var (key, value) in Settings)
        {
            if (string.IsNullOrWhiteSpace(key) || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') || value is null)
                throw new ArgumentException("Environment setting keys must use letters, digits, dots, hyphens or underscores and values must not be null.");
        }
    }

    /// <summary>Projects into host configuration, never resource-template metadata.</summary>
    public IReadOnlyDictionary<string, string?> ToConfiguration()
    {
        Validate();
        var values = new Dictionary<string, string?>();
        void Add(string key, string? value) { if (value is not null) values[$"{SectionName}:{key}"] = value; }
        Add("DisplayName", DisplayName);
        Add("Theme:ApplicationName", Theme.ApplicationName);
        Add("Theme:LogoPath", Theme.LogoPath);
        Add("Theme:StyleSheetPath", Theme.StyleSheetPath);
        Add("Theme:AccentColor", Theme.AccentColor);
        foreach (var (key, value) in Theme.Light) Add($"Theme:Light:{key}", value);
        foreach (var (key, value) in Theme.Dark) Add($"Theme:Dark:{key}", value);
        foreach (var (key, value) in Settings) Add($"Settings:{key}", value);
        return values;
    }
}

/// <summary>Administrator-owned theme. Light and Dark are color schemes within it, not user-selectable themes.</summary>
public sealed class CloudShellEnvironmentTheme
{
    public string? ApplicationName { get; set; }
    public string? LogoPath { get; set; }
    public string? StyleSheetPath { get; set; }
    public string? AccentColor { get; set; }
    public Dictionary<string, string> Light { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Dark { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> ColorTokens { get; } = Array.AsReadOnly(new[]
    {
        "topbar-background", "topbar-foreground", "navigation-background", "navigation-foreground",
        "page", "surface", "text", "text-muted", "stroke"
    });

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(Light);
        ArgumentNullException.ThrowIfNull(Dark);
        ValidateAsset(LogoPath);
        ValidateAsset(StyleSheetPath);
        if (AccentColor is not null) ValidateColor(AccentColor);
        foreach (var (key, value) in Light.Concat(Dark))
        {
            if (!ColorTokens.Contains(key, StringComparer.Ordinal))
                throw new ArgumentException($"Unsupported environment color token '{key}'.");
            ValidateColor(value);
        }
    }

    private static void ValidateColor(string value)
    {
        if (value is null || value.Length != 7 || value[0] != '#' || !value.Skip(1).All(char.IsAsciiHexDigit))
            throw new ArgumentException("Environment colors must be six-digit hexadecimal colors, such as #164e63.");
    }

    private static void ValidateAsset(string? path)
    {
        if (path is not null && (path.Length < 2 || path[0] != '/' || path[1] == '/' ||
            path.Any(c => char.IsControl(c) || c is '\\' or '?' or '#') || path.Split('/').Any(s => s is "." or "..") || path.Contains('%')))
            throw new ArgumentException("Environment assets must use same-origin root-relative paths without query, fragment or traversal segments.");
    }
}

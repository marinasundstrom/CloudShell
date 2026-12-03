using CloudShell.Configuration;

namespace CloudShell.Hosting.Shell;

public static class EnvironmentThemeStyles
{
    public static string Create(CloudShellEnvironmentTheme theme)
    {
        theme.Validate();
        var declarations = CloudShellEnvironmentTheme.ColorTokens
            .Where(key => theme.Light.ContainsKey(key) || theme.Dark.ContainsKey(key))
            .Select(key => $"--cloudshell-{key}:light-dark({theme.Light.GetValueOrDefault(key) ?? theme.Dark[key]},{theme.Dark.GetValueOrDefault(key) ?? theme.Light[key]});");
        return ":root{" + string.Concat(declarations) + "}";
    }
}

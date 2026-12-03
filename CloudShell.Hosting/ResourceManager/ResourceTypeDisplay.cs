using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Shell;

namespace CloudShell.Hosting.ResourceManager;

internal static class ResourceTypeDisplay
{
    public static string GetName(Resource resource, ShellCatalog catalog)
    {
        var displayName = catalog.ResourceTypes.FirstOrDefault(type =>
            string.Equals(type.Id, resource.EffectiveTypeId, StringComparison.OrdinalIgnoreCase))?.DisplayName;
        return string.IsNullOrWhiteSpace(displayName) ? resource.Kind : displayName;
    }
}

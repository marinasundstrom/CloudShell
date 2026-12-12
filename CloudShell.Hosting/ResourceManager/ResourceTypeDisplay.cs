using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.Shell;

namespace CloudShell.Hosting.ResourceManager;

internal static class ResourceTypeDisplay
{
    public static ResourceTypeContribution? Resolve(Resource resource, ShellCatalog catalog) =>
        catalog.ResourceTypes.FirstOrDefault(type =>
            string.Equals(type.Id, resource.EffectiveTypeId, StringComparison.OrdinalIgnoreCase));

    public static string GetName(Resource resource, ShellCatalog catalog)
    {
        var displayName = Resolve(resource, catalog)?.DisplayName;
        return string.IsNullOrWhiteSpace(displayName) ? resource.Kind : displayName;
    }
}

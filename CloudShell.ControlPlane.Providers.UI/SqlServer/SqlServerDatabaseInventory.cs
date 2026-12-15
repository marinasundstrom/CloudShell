using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers.UI.SqlServer;

/// <summary>Matches visible database registrations to their server, without querying SQL.</summary>
public static class SqlServerDatabaseInventory
{
    internal static string StateLabel(ResourceState? state) => state?.ToString() ?? "Not reported";

    internal static string StateFilter(string? query) =>
        string.Equals(query, "unreported", StringComparison.OrdinalIgnoreCase) ? StateLabel(null) :
        Enum.GetNames<ResourceState>().FirstOrDefault(name => string.Equals(name, query, StringComparison.OrdinalIgnoreCase)) ?? "all";

    internal static int PreviewPriority(ResourceState? state) => state switch
    {
        ResourceState.Degraded => 0,
        ResourceState.Unknown => 1,
        ResourceState.Starting or ResourceState.Stopping => 2,
        _ => 3
    };

    public static bool BelongsTo(Resource database, string serverResourceId) =>
        BuiltInProviderResourceUiTypes.IsSqlDatabase(database.EffectiveTypeId) &&
        (string.Equals(database.ParentResourceId, serverResourceId, StringComparison.OrdinalIgnoreCase) ||
         string.Equals(database.OwnerResourceId, serverResourceId, StringComparison.OrdinalIgnoreCase) ||
         database.DependsOn.Any(dependency =>
             string.Equals(dependency, serverResourceId, StringComparison.OrdinalIgnoreCase)));
}

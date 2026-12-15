namespace CloudShell.ControlPlane.Providers.UI.DeviceRegistry.Pages;

internal static class DeviceDisplay
{
    internal const string NotReported = "Not reported";

    internal static string FormatTimestamp(DateTimeOffset timestamp) =>
        timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    internal static string FormatOptionalTimestamp(DateTimeOffset? timestamp) =>
        timestamp is null
            ? "Never"
            : FormatTimestamp(timestamp.Value);

    internal static string FormatOptionalValue(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? NotReported
            : value;

    internal static string FormatStatus(DeviceRegistryRuntimeDevice device) =>
        device.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" => "Active",
            "active" => "Active",
            "disabled" => "Disabled",
            "revoked" => "Revoked",
            _ => "Unknown"
        };

    internal static string FormatLastSeenTransport(DeviceRegistryRuntimeDevice device) =>
        string.IsNullOrWhiteSpace(device.LastSeenTransport)
            ? NotReported
            : device.LastSeenTransport.ToUpperInvariant();

    internal static string FormatEnrollmentProfile(DeviceRegistryRuntimeDevice device)
    {
        if (string.IsNullOrWhiteSpace(device.EnrollmentProfileName))
        {
            return "No profile";
        }

        return string.IsNullOrWhiteSpace(device.EnrollmentProfileKind)
            ? device.EnrollmentProfileName
            : $"{device.EnrollmentProfileName} ({FormatEnrollmentProfileKind(device.EnrollmentProfileKind)})";
    }

    internal static string FormatEnrollmentProfileKind(string kind) =>
        kind.Trim().ToLowerInvariant() switch
        {
            "group" => "Group",
            "individual" => "Individual",
            _ => "Custom"
        };
}

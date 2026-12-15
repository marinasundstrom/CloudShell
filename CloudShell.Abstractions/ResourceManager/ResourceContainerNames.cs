using System.Security.Cryptography;
using System.Text;

namespace CloudShell.Abstractions.ResourceManager;

/// <summary>Readable runtime names; never a substitute for resource identity or ownership checks.</summary>
public static class ResourceContainerNames
{
    public static string Create(string resourceId, string resourceName, string environmentName,
        string role, string? nameScope = null, string? instanceId = null, int maxLength = 100)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        if (role.Length > 32 || !char.IsAsciiLetterOrDigit(role[0]) || !char.IsAsciiLetterOrDigit(role[^1]) ||
            role.Any(c => !(c is >= 'a' and <= 'z' || char.IsAsciiDigit(c) || c == '-')))
            throw new ArgumentException("Use a lower-case ASCII role of at most 32 characters, separated with hyphens.", nameof(role));
        return $"{CreatePrefix(resourceId, resourceName, environmentName, nameScope, instanceId, maxLength - role.Length - 1)}-{role}";
    }

    public static string CreatePrefix(string resourceId, string resourceName, string environmentName,
        string? nameScope = null, string? instanceId = null, int maxLength = 81)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        if (maxLength < 32) throw new ArgumentOutOfRangeException(nameof(maxLength), "At least 32 characters are required for an ownership prefix.");
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{instanceId}|{nameScope}|{environmentName}|{resourceId}")), 0, 4).ToLowerInvariant();
        // Reserve the prefix, separators, and identity before dividing the readable budget.
        var available = maxLength - 21;
        var environment = Segment(environmentName, Math.Min(20, available / 2));
        var name = Segment(resourceName, Math.Min(40, available - environment.Length));
        return $"cloudshell-{environment}-{name}-{identity}";
    }

    private static string Segment(string value, int limit)
    {
        var normalized = string.Concat(value.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')).Trim('-');
        if (normalized.Length == 0) normalized = "resource";
        return normalized[..Math.Min(normalized.Length, limit)].TrimEnd('-');
    }
}

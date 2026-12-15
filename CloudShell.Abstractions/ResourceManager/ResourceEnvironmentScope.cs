using System.Security.Cryptography;
using System.Text;

namespace CloudShell.Abstractions.ResourceManager;

/// <summary>Stable host-owned discovery scope, not an authorization or tenancy boundary.</summary>
public sealed record ResourceEnvironmentScope(string InstanceId, string EnvironmentId)
{
    public static ResourceEnvironmentScope Create(string contentRoot, string environmentName, string? instanceId = null, string? environmentId = null) =>
        new(string.IsNullOrWhiteSpace(instanceId) ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(contentRoot))))[..12].ToLowerInvariant() : instanceId.Trim(),
            string.IsNullOrWhiteSpace(environmentId) ? environmentName : environmentId.Trim());
}

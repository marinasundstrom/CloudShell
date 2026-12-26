using CloudShell.Abstractions.Authorization;

namespace CloudShell.Abstractions.ControlPlane;

/// <summary>Public mount relative to the installation. Empty means the installation root.</summary>
public sealed record CloudShellEnvironmentRoute(string EnvironmentId, string Mount)
{
    public static string ValidateMount(string mount)
    {
        if (mount != "")
            foreach (var segment in mount.Split('/'))
                if (TenantMembership.RequireId(segment) is "." or "..")
                    throw new ArgumentException("Invalid environment mount.");
        return mount;
    }
}

/// <summary>Caller-specific candidates. Each destination must independently admit the caller.</summary>
public sealed record CloudShellInstallation(string InstallationId, string? TenantId, string Actor,
    IReadOnlyList<CloudShellEnvironmentRoute> Environments);

public sealed record CloudShellConnectionIdentity(string InstallationId, string? TenantId, string EnvironmentId, string Actor)
{
    public const string Header = "CloudShell-Context";
    public string ToHeaderValue() => $"{InstallationId}/{TenantId}/{EnvironmentId}/{Actor}";
}

/// <summary>Portable selection without a credential or a cached destination URL.</summary>
public sealed record CloudShellContext(Uri Installation, CloudShellConnectionIdentity Identity);

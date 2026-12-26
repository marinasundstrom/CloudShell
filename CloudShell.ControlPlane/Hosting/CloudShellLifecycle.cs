using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Hosting;

/// <summary>Local administrative operations on the configured assignment, without starting a server.</summary>
public static class CloudShellLifecycle
{
    /// <summary>Register the configured tenant without assigning an environment.</summary>
    public static void CreateTenant(IHostApplicationBuilder builder) =>
        ResourceStorage.Prepare(builder.Configuration, builder.Environment, AssignmentOperation.CreateTenant);

    /// <summary>Register the configured environment and its tenant, if present.</summary>
    public static void CreateEnvironment(IHostApplicationBuilder builder) =>
        ResourceStorage.Prepare(builder.Configuration, builder.Environment, AssignmentOperation.CreateEnvironment);
}

internal enum AssignmentOperation { Startup, CreateTenant, CreateEnvironment }

using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using Microsoft.Extensions.Configuration;
using System.ComponentModel;
using System.Diagnostics;

namespace CloudShell.ControlPlane.Hosting;

// Only the host administrator configures executable paths. No resource or request
// can select a command or provide arguments. Retries reuse the pinned handler.
internal static class ResourceStoragePreparation
{
    internal static AssignmentLifecycle? Run(IConfiguration config, string? tenant, string? environment, string state, string files, string partition,
        AssignmentOperation operation, Func<string> lifecycleDatabase)
    {
        var section = config.GetSection("CloudShell:ResourceStorage:Preparation");
        var lifecycle = config.GetSection("CloudShell:Lifecycle");
        var startup = operation == AssignmentOperation.Startup;
        if ((operation is AssignmentOperation.CreateEnvironment or AssignmentOperation.CreateTenant) && !lifecycle.Exists())
            throw new InvalidOperationException("Explicit creation requires CloudShell lifecycle configuration.");
        if (!section.Exists() && !lifecycle.Exists()) return null;
        var onTenant = Script(lifecycle["TenantCreatedScript"]);
        var onEnvironment = environment is null ? null : Script(lifecycle["EnvironmentCreatedScript"]);
        var register = onTenant is not null || onEnvironment is not null;
        if (lifecycle.Exists() && !register && !(section.Exists() &&
            lifecycle.GetSection("Coordination").Exists() && (startup || operation == AssignmentOperation.Recovery)))
            throw new InvalidOperationException("Lifecycle registration requires a creation script.");
        var tenantScript = startup ? Script(section["TenantScript"]) : null;
        var environmentScript = startup ? Script(section["EnvironmentScript"]) : null;
        if ((tenantScript is not null || onTenant is not null) && tenant is null)
            throw new InvalidOperationException("Tenant preparation requires a tenant assignment.");
        if (startup && section.Exists() && tenantScript is null && environmentScript is null)
            throw new InvalidOperationException("Storage preparation requires a script.");
        if (environment is not null) TenantMembership.RequireId(environment);
        var seconds = startup ? Timeout(section) : 0;
        var creationSeconds = Timeout(lifecycle);

        static int Timeout(IConfigurationSection options) =>
            int.TryParse(options["TimeoutSeconds"] ?? "30", out var value) && value is >= 1 and <= 300
                ? value : throw new InvalidOperationException("Storage preparation timeout must be 1 to 300 seconds.");

        var tenantPartition = tenant is null ? null : partition.Split('/')[0];
        // Pin coordinator and script selection to the admitted startup assignment.
        var snapshot = new ConfigurationBuilder().AddInMemoryCollection(
            lifecycle.GetSection("Coordination").AsEnumerable()).Build().GetSection("CloudShell:Lifecycle:Coordination");
        var registration = new AssignmentLifecycle(tenant, environment, tenantPartition, environment is null ? null : partition,
            snapshot.Exists()
                ? () => new SqlServerAssignmentJournal(snapshot, tenantPartition ?? partition, Math.Max(seconds, creationSeconds))
                : () => new LocalAssignmentJournal(lifecycleDatabase(), Math.Max(seconds, creationSeconds)),
            onTenant is null ? null : e => Execute(onTenant, "tenant", e.Partition, e.AttemptId, e),
            onEnvironment is null ? null : e => Execute(onEnvironment, "environment", e.Partition, e.AttemptId, e));
        if (register && operation != AssignmentOperation.Recovery) registration.Register();

        if (tenantScript is not null || environmentScript is not null)
        {
            using var journal = registration.Open();
            if (tenantScript is not null)
                journal.History.Run(partition, null, "tenant", PreparationTrigger.Startup,
                    id => Execute(tenantScript, "tenant", tenantPartition!, id));
            if (environmentScript is not null)
                journal.History.Run(partition, null, "environment", PreparationTrigger.Startup,
                    id => Execute(environmentScript, "environment", partition, id));
        }
        return registration;

        ScriptResult Execute(string script, string phase, string relative, Guid attemptId, AssignmentEvent? creation = null)
        {
            if (!File.Exists(script) || new FileInfo(script).LinkTarget is not null)
                return new(PreparationOutcome.ScriptUnavailable);
            var start = new ProcessStartInfo(script)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(script)!,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            var variables = start.Environment;
            variables.Clear();
            if (OperatingSystem.IsWindows()) variables["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot");
            else variables["PATH"] = "/usr/bin:/bin";
            variables["CLOUDSHELL_ATTEMPT_ID"] = attemptId.ToString("N");
            variables["CLOUDSHELL_PHASE"] = phase;
            if (creation is not null)
            {
                variables["CLOUDSHELL_EVENT"] = creation.Kind.ToString();
                variables["CLOUDSHELL_EVENT_ID"] = creation.Id;
            }
            variables["CLOUDSHELL_TENANT_ID"] = tenant ?? "";
            if (phase == "environment") variables["CLOUDSHELL_ENVIRONMENT_ID"] = environment;
            variables["CLOUDSHELL_STATE_ROOT"] = state;
            variables["CLOUDSHELL_FILES_ROOT"] = files;
            variables["CLOUDSHELL_PARTITION"] = relative;

            var started = false;
            using var process = new Process { StartInfo = start };
            try
            {
                started = process.Start();
                process.StandardInput.Close();
                var completion = Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null),
                    process.StandardError.BaseStream.CopyToAsync(Stream.Null), process.WaitForExitAsync());
                completion.WaitAsync(TimeSpan.FromSeconds(creation is null ? seconds : creationSeconds)).GetAwaiter().GetResult();
                return new(process.ExitCode == 0 ? PreparationOutcome.Succeeded : PreparationOutcome.NonZeroExit,
                    process.ExitCode);
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException or TimeoutException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception kill) when (kill is InvalidOperationException or Win32Exception or AggregateException) { }
                return new(error is TimeoutException ? PreparationOutcome.TimedOut :
                    started ? PreparationOutcome.ExecutionFailed : PreparationOutcome.LaunchFailed);
            }
        }
    }

    private static string? Script(string? path)
    {
        if (path is null) return null;
        if (!Path.IsPathFullyQualified(path))
            throw new InvalidOperationException("Storage preparation requires an absolute executable path.");
        return path;
    }
}

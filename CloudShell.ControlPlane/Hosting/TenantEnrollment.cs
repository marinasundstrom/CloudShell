using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace CloudShell.ControlPlane.Hosting;

// Only installed external signup hosts can switch. Commit after restoring and checking Identity.
internal sealed record TenantEnrollment(TenantIdentityProvider Destination, bool OriginalRetired, Action Commit);

public sealed partial class CloudShellInstallationSetup
{
    private TenantEnrollment? Enrollment(WebApplicationBuilder builder, Assignment assignment, TenantIdentityProvider? linked)
    {
        const string prefix = "Authentication:LinkedOpenIdConnect:";
        var useDestination = builder.Configuration.GetValue<bool>(prefix + "UseForEnrollment");
        var retire = assignment.OriginalRetired || builder.Configuration.GetValue<bool>(prefix + "RetireOriginal");
        if (assignment.EnrollmentProvider is null && retire)
            throw new InvalidOperationException("Switch tenant enrollment and restart before retiring the original identity provider.");
        if (assignment.EnrollmentProvider is null && !useDestination) return null;
        if (assignment.Provider is null || linked is null || linked.Authority == assignment.Provider.Authority ||
            assignment.EnrollmentProvider is { } saved && saved != linked)
            throw new InvalidOperationException("Tenant enrollment requires the configured destination issuer and client.");

        var next = assignment with { EnrollmentProvider = linked, OriginalRetired = retire };
        return new(linked, retire, () =>
        {
            if (next == assignment) return;
            using var gate = new FileStream(Path.Combine(directory, "setup.lock"), FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.None);
            if (Read(Ready) != assignment)
                throw new InvalidOperationException("The installation changed during tenant enrollment setup. Restart the host.");
            var temp = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, File.GetUnixFileMode(Ready));
                    JsonSerializer.Serialize(stream, next);
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, Ready, overwrite: true);
            }
            finally { File.Delete(temp); }
        });
    }
}

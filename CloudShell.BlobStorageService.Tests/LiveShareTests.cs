using CloudShell.Abstractions.Hosting;
using System.Net;
using IOPath = System.IO.Path;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests
{
    private sealed class ShareFactAttribute : FactAttribute
    {
        public ShareFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("CLOUDSHELL_SMB_FIXTURE") != "1")
                Skip = "Run eng/containers/verify-resource-storage-smb.sh";
        }
    }

    [ShareFact, Trait("Category", "Integration"), Trait("Category", "DockerIntegration")]
    public async Task ManagedBlobsRespectServerPermissionsAcrossLiveMounts()
    {
        (string User, string Tenant, string Environment)[] assignments =
            [("one", "alpha", "test"), ("two", "alpha", "prod"), ("three", "beta", "test")];

        foreach (var restart in new[] { false, true })
        foreach (var (user, tenant, environment) in assignments)
        {
            var mount = "/mnt/" + user;
            Assert.True(File.ReadLines("/proc/self/mountinfo").Any(line =>
                line.Contains($" {mount} ") && line.Contains(" - cifs ")), "Expected a CIFS mount.");
            await using var app = await StartManagedAsync(user, config =>
            {
                config["CloudShell:ResourceStorage:Root"] = IOPath.Combine(root.FullName, "state");
                config["CloudShell:Lifecycle:TenantCreatedScript"] = "/usr/local/bin/create-assignment";
                config["CloudShell:Lifecycle:EnvironmentCreatedScript"] = "/usr/local/bin/create-assignment";
                config["CloudShell:ResourceStorage:FilesRoot"] = mount;
                config["CloudShell:ResourceStorage:FilesRootId"] = "fixture";
                config["CloudShell:ResourceStorage:Preparation:EnvironmentScript"] = "/usr/local/bin/prepare-environment";
                config["CloudShell:EnvironmentAccess:TenantId"] = tenant;
                config["CloudShell:EnvironmentAccess:EnvironmentId"] = environment;
                config["CloudShell:EnvironmentAccess:Members:0:Issuer"] = Issuer;
                config["CloudShell:EnvironmentAccess:Members:0:Subject"] = "alice";
                config["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = environment;
                config["Authentication:ServiceBearer:Enabled"] = "true";
                config["Authentication:ServiceBearer:Issuer"] = Issuer;
                config["Authentication:ServiceBearer:Audience"] = user;
                config["Authentication:ServiceBearer:SigningKeyPem"] = key.ExportSubjectPublicKeyInfoPem();
            });
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            Authorize(http, audience: user, subject: "alice");
            if (!restart)
            {
                Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(Content)).StatusCode);
                (await http.PutAsync(Content, new StringContent(user))).EnsureSuccessStatusCode();
            }
            Assert.Equal(user, await http.GetStringAsync(Content));
            var storage = app.Services.GetRequiredService<IResourceStorage>();
            var directory = storage.GetFileDirectory("blob-objects");
            var prepared = IOPath.GetFullPath("../../prepared", directory);
            Assert.Equal($"{tenant}/{environment}", File.ReadAllText(prepared));
            File.Delete(prepared);
            var receipt = IOPath.GetFullPath("../../created", directory);
            Assert.Equal($"{tenant}/{environment}", File.ReadAllText(receipt));
            var file = Assert.Single(Directory.GetFiles(directory, "*.blob"));
            Assert.Equal(user, File.ReadAllText(file));
            foreach (var other in assignments.Where(a => a.User != user))
            {
                var foreign = IOPath.Combine("/mnt", other.User, IOPath.GetRelativePath(mount, file));
                Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllText(foreign));
                Assert.Throws<UnauthorizedAccessException>(() => File.WriteAllText(foreign + ".probe", "denied"));
            }
            if (restart)
            {
                (await http.DeleteAsync(Content)).EnsureSuccessStatusCode();
                Assert.Empty(Directory.GetFiles(directory, "*.blob"));
            }
        }
    }
}

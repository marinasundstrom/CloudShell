using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed class LifecycleAdministrationTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();

    private sealed class AuditSink : IAccessAuditSink
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<AccessAuditEntry> Entries = new();
        public void Append(AccessAuditEntry entry) => Entries.Enqueue(entry);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RecoveryAdmitsOnlyDestinationAdministratorsAndRetriesExactlyTheSelectedEvent()
    {
        if (OperatingSystem.IsWindows()) return;
        const string issuer = "https://issuer.example.test";
        const string route = "/api/control-plane/v1/lifecycle-events";
        var script = Path.Combine(root.FullName, "private-script");
        File.WriteAllText(script, """
            #!/bin/sh
            echo "$CLOUDSHELL_EVENT_ID" >> attempts
            echo "$CLOUDSHELL_ATTEMPT_ID" >> invocations
            echo private-output >&2
            test -f ready
            """);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        using var key = RSA.Create(2048);
        using var authority = new BuiltInAuthorityTokenService(Options.Create(new CloudShellAuthenticationOptions
        {
            BuiltInAuthority = new() { Issuer = issuer, SigningKeyPem = key.ExportPkcs8PrivateKeyPem() }
        }));
        var sink = new AuditSink();
        WebApplicationBuilder Builder(string environment)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ContentRootPath = root.FullName,
                Args = ["--hostBuilder:reloadConfigOnChange=false"]
            });
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<IAccessAuditSink>(sink);
            var config = builder.Configuration;
            config["CloudShell:EnvironmentAccess:TenantId"] = "alpha";
            config["CloudShell:EnvironmentAccess:EnvironmentId"] = environment;
            config["CloudShell:EnvironmentAccess:Members:0:Issuer"] = issuer;
            config["CloudShell:EnvironmentAccess:Members:0:Subject"] = "alice";
            config["CloudShell:EnvironmentAccess:Members:0:EnvironmentIds:0"] = environment;
            config["CloudShell:EnvironmentAccess:Members:1:Issuer"] = issuer;
            config["CloudShell:EnvironmentAccess:Members:1:Subject"] = "second-admin";
            config["CloudShell:EnvironmentAccess:Members:1:EnvironmentIds:0"] = environment;
            config["CloudShell:ResourceStorage:Root"] = "state";
            config["CloudShell:ResourceStorage:FilesRoot"] = "missing";
            config["CloudShell:ResourceStorage:FilesRootId"] = "share";
            config["CloudShell:Lifecycle:EnvironmentCreatedScript"] = script;
            config["Authentication:ServiceBearer:Enabled"] = "true";
            config["Authentication:ServiceBearer:Issuer"] = issuer;
            config["Authentication:ServiceBearer:Audience"] = "admin";
            config["Authentication:ServiceBearer:SigningKeyPem"] = key.ExportSubjectPublicKeyInfoPem();
            return builder;
        }
        Assert.Throws<InvalidOperationException>(() => CloudShellLifecycle.CreateEnvironment(Builder("prod")));
        Assert.Throws<InvalidOperationException>(() => CloudShellLifecycle.CreateEnvironment(Builder("test")));
        var attempts = Path.Combine(root.FullName, "attempts");
        var ids = File.ReadAllLines(attempts).Select(Guid.Parse).ToArray();
        // Simulate upgrading a journal with existing attempts and no attribution columns.
        var database = Assert.Single(root.GetFiles("assignments.db", SearchOption.AllDirectories));
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = database.FullName, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                ALTER TABLE preparation_attempts DROP COLUMN RetryActor;
                ALTER TABLE preparation_attempts DROP COLUMN AuditEventId;
                """;
            command.ExecuteNonQuery();
        }
        await using var app = CloudShellLifecycle.BuildRecoveryHost(Builder("test"));
        await app.StartAsync();
        using var http = app.GetTestClient();
        var client = new RemoteControlPlane(http);
        void Login(string subject, string permission) =>
            http.DefaultRequestHeaders.Authorization = new("Bearer", authority.IssueToken(
                [new Claim("sub", subject), new Claim(CloudShellAuthorizationClaimTypes.Permission, permission)],
                "admin", []).AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(route)).StatusCode);
        Login("other", CloudShellPermissions.All);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(route)).StatusCode);
        Login("alice", CloudShellPermissions.Shell.Configure);
        Assert.Null(await client.ReviewLifecycleEventsAsync());
        Assert.Null(await client.RetryLifecycleEventAsync(ids[1]));
        Login("alice", CloudShellPermissions.ControlPlane.Configure);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/control-plane/v1/resources")).StatusCode);
        using var response = await http.GetAsync(route);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-", json);
        Assert.DoesNotContain(root.FullName, json);
        var review = await client.ReviewLifecycleEventsAsync();
        Assert.Equal("alpha", review!.TenantId);
        Assert.Equal("test", review.EnvironmentId);
        Assert.Equal(2, review.Events.Count);
        Assert.Empty(review.Events[0].Attempts);
        var original = Assert.Single(review.Events[1].Attempts);
        Assert.Equal(PreparationTrigger.Registration, original.Trigger);
        Assert.Equal(PreparationOutcome.NonZeroExit, original.Outcome);
        Assert.Equal(1, original.ExitCode);
        Assert.Equal(1, original.Number);
        Assert.True(original.FinishedUtc >= original.StartedUtc);
        Assert.DoesNotContain(ids[0].ToString(), json);
        Assert.Equal(ids[1], Assert.Single(review.Events, e => e.CanRetry).EventId);
        Assert.Null(await client.RetryLifecycleEventAsync(ids[0]));
        Assert.Null(await client.RetryLifecycleEventAsync(review.Events[0].EventId));
        Assert.False(await client.RetryLifecycleEventAsync(ids[1]));
        Login("second-admin", CloudShellPermissions.ControlPlane.Configure);
        File.WriteAllText(Path.Combine(root.FullName, "ready"), "");
        var results = await Task.WhenAll(client.RetryLifecycleEventAsync(ids[1]), client.RetryLifecycleEventAsync(ids[1]));
        Assert.Single(results, r => r == true);
        Assert.Single(results, r => r is null);
        Assert.Null(await client.RetryLifecycleEventAsync(ids[1]));
        var completed = (await client.ReviewLifecycleEventsAsync())!;
        Assert.All(completed.Events, e => Assert.NotNull(e.CompletedUtc));
        var history = completed.Events[1].Attempts;
        Assert.Equal([3L, 2L, 1L], history.Select(a => a.Number));
        Assert.Equal([PreparationOutcome.Succeeded, PreparationOutcome.NonZeroExit, PreparationOutcome.NonZeroExit],
            history.Select(a => a.Outcome));
        Assert.Equal(0, history[0].ExitCode);
        Assert.All(history.Take(2), a => Assert.Equal(PreparationTrigger.Retry, a.Trigger));
        Assert.Null(original.RetryAudit);
        var retries = sink.Entries.Where(e => e.Operation == "retry-lifecycle" && e.Outcome != "unavailable").ToArray();
        Assert.Equal(["failed", "completed"], retries.Select(e => e.Outcome));
        Assert.NotEqual(retries[0].Actor, retries[1].Actor);
        Assert.Equal(retries.Reverse().Select(e => new PreparationRetryAudit(e.Actor, e.EventId)),
            history.Take(2).Select(a => a.RetryAudit));
        var report = await http.GetStringAsync(route);
        Assert.DoesNotContain("alice", report);
        Assert.DoesNotContain("second-admin", report);
        Assert.DoesNotContain(issuer, report);
        Assert.Equal(original, history[2]);
        Assert.Equal(File.ReadAllLines(Path.Combine(root.FullName, "invocations")).Skip(1).Reverse().Select(Guid.Parse),
            history.Select(a => a.AttemptId));
        Assert.Equal(3, history.Select(a => a.AttemptId).Distinct().Count());
        Assert.Equal(4, File.ReadAllLines(attempts).Length);
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "missing")));

        // Every-start checks are scoped to this environment and never become retryable creation events.
        var startup = Builder("test");
        startup.Configuration["CloudShell:ResourceStorage:Preparation:EnvironmentScript"] = Path.Combine(root.FullName, "gone");
        Assert.Throws<InvalidOperationException>(() => startup.AddCloudShellControlPlane());
        var other = Builder("prod");
        other.Configuration["CloudShell:ResourceStorage:Preparation:TenantScript"] = script;
        Assert.Throws<IOException>(() => other.AddCloudShellControlPlane());
        var slow = Builder("test");
        var timeout = Path.Combine(root.FullName, "timeout");
        File.WriteAllText(timeout, "#!/bin/sh\nsleep 10\n");
        File.SetUnixFileMode(timeout, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        slow.Configuration["CloudShell:ResourceStorage:Preparation:TimeoutSeconds"] = "1";
        slow.Configuration["CloudShell:ResourceStorage:Preparation:EnvironmentScript"] = timeout;
        Assert.Throws<TimeoutException>(() => slow.AddCloudShellControlPlane());
        var latest = (await client.ReviewLifecycleEventsAsync())!;
        Assert.Empty(latest.TenantStartupAttempts);
        Assert.Equal([PreparationOutcome.TimedOut, PreparationOutcome.ScriptUnavailable],
            latest.EnvironmentStartupAttempts.Select(a => a.Outcome));
        Assert.All(latest.EnvironmentStartupAttempts, a =>
        {
            Assert.Null(a.ExitCode);
            Assert.Equal(PreparationTrigger.Startup, a.Trigger);
            Assert.Null(a.RetryAudit);
            Assert.NotNull(a.FinishedUtc);
        });
    }

    public void Dispose() => root.Delete(true);
}

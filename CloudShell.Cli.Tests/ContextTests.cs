using CloudShell.Abstractions.ControlPlane;
using CloudShell.Cli;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Diagnostics;
using System.Text.Json;

namespace CloudShell.Cli.Tests;

public sealed class ContextTests
{
    [Theory]
    [InlineData("http://server.example")]
    [InlineData("https://user:password@server.example")]
    [InlineData("https://server.example/?secret=value")]
    [InlineData("https://server.example/#fragment")]
    public void RejectsUnsafeAddresses(string address)
    {
        var error = Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(["environment", "list", address]));
        Assert.DoesNotContain(address, error.Message);
    }

    [Fact]
    public void ContextChangesAreAtomicAndMalformedStateDoesNotSelectLocal()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "contexts.json");
            var store = new ContextStore(path);
            var initial = store.Read();
            SavedContext item = new("team", new(new("https://team.example/"),
                new("work", "acme", "test", new string('A', 64))), "developer");
            store.Update(initial, new("team", [item]));
            Assert.Equal(item, store.Read().Current);
            Assert.Throws<InvalidOperationException>(() => store.Update(initial, initial));
            Assert.Equal(item, store.Read().Current);
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            File.WriteAllText(path, "{");
            Assert.Throws<InvalidOperationException>(() => store.Read());
        }
        finally { root.Delete(true); }
    }

    [Fact, Trait("Category", "Integration")]
    public async Task CliRechecksSavedSelectionAndNeverFallsBackAfterDenial()
    {
        var root = Directory.CreateTempSubdirectory();
        await using var app = WebApplication.CreateBuilder().Build();
        var actor = new string('A', 64);
        var credential = Guid.NewGuid().ToString("N");
        var reads = 0;
        var denied = false;
        app.Use(async (http, next) =>
        {
            if (http.Request.Headers.Authorization != $"Bearer {credential}") http.Response.StatusCode = 401;
            else await next();
        });
        app.MapGet("/api/control-plane/v1/installation", () => new CloudShellInstallation("work", "alpha", actor,
            [new("test", "dev"), new("prod", "live")]));
        app.MapGet("/{mount}/api/control-plane/v1/connection", (string mount) =>
            denied || mount != "dev" ? Results.StatusCode(403) :
            Results.Ok(new CloudShellConnectionIdentity("work", "alpha", "test", actor)));
        app.MapGet("/dev/api/control-plane/v1/resources", (HttpContext http) =>
        {
            if (http.Request.Headers[CloudShellConnectionIdentity.Header] != $"work/alpha/test/{actor}")
                return Results.StatusCode(403);
            Interlocked.Increment(ref reads);
            return Results.Ok(Array.Empty<object>());
        });
        try
        {
            app.Urls.Add("http://127.0.0.1:0");
            await app.StartAsync();
            var url = app.Urls.Single();
            File.WriteAllText(Path.Combine(root.FullName, "config.json"), JsonSerializer.Serialize(new
            {
                profiles = new { developer = new { credential = new { kind = "staticBearer", accessToken = credential } } }
            }));
            var visible = await Run(0, "environment", "list", url, "--profile", "developer");
            Assert.Contains("test", visible);
            Assert.DoesNotContain("prod", visible);
            await Run(0, "context", "add", "team", url, "--environment", "test", "--profile", "developer");
            Assert.DoesNotContain(credential, File.ReadAllText(Path.Combine(root.FullName, "contexts.json")));
            await Run(1, "environment", "use", "prod");
            Assert.Contains("test", await Run(0, "context", "show"));
            await Run(0, "resource", "list");
            denied = true;
            await Run(1, "resource", "list");
            await Run(1, "context", "use", "team");
            Assert.Equal(1, reads);
            await Run(0, "context", "clear");
            Assert.Null(new ContextStore(Path.Combine(root.FullName, "contexts.json")).Read().Current);
        }
        finally { root.Delete(true); }

        async Task<string> Run(int expected, params string[] args)
        {
            var info = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root.FullName, RedirectStandardOutput = true, UseShellExecute = false
            };
            info.ArgumentList.Add(typeof(CloudShellCli).Assembly.Location);
            foreach (var arg in args) info.ArgumentList.Add(arg);
            info.Environment["CLOUDSHELL_CONFIG_DIR"] = root.FullName;
            info.Environment.Remove("CLOUDSHELL_PROFILE");
            info.Environment.Remove("CLOUDSHELL_CONTROL_PLANE_TOKEN");
            using var process = Process.Start(info)!;
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.DoesNotContain(credential, output);
            Assert.True(process.ExitCode == expected, output);
            return output;
        }
    }
}

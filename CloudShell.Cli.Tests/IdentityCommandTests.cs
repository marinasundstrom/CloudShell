using CloudShell.Abstractions.ControlPlane;
using CloudShell.Cli;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Text.Json;

namespace CloudShell.Cli.Tests;

public sealed class IdentityCommandTests
{
    [Fact]
    public void IdentityCommandsDoNotTakeSecrets()
    {
        var login = Assert.IsType<IdentityCommand>(CommandLineParser.Parse(
            ["login", "https://team.example/org", "--context", "team", "--environment", "test", "--no-browser"]));
        Assert.Equal("https://team.example/org/", login.Installation!.AbsoluteUri);
        Assert.True(login.NoBrowser);
        Assert.Equal("test", login.EnvironmentId);
        Assert.Equal("team", login.Name);
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(["login", "http://team.example"]));
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(["login", "https://team.example?token=bad"]));
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(["login", "--password", "bad"]));
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(["logout", "--environment", "test"]));
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(["whoami", "--bearer-token", "bad"]));
    }

    [Fact, Trait("Category", "Integration")]
    public async Task LoginOnlyPromptsWithUserCodeAndPollsUntilAuthorized()
    {
        await using var app = WebApplication.CreateBuilder().Build();
        var device = Guid.NewGuid().ToString("N");
        var bearer = Guid.NewGuid().ToString("N");
        int polls = 0;
        app.MapGet("/team/api/auth/v1/cli", () => new CloudShellLogin("cli", null, "ControlPlane.Access"));
        app.MapPost("/team/api/auth/v1/cli/device", () => Results.Ok(new
        {
            device_code = device, user_code = "TEST-CODE", expires_in = 20, interval = 1
        }));
        app.MapPost("/team/api/auth/v1/cli/token", async (HttpContext http) =>
        {
            var form = await http.Request.ReadFormAsync();
            Assert.Equal(device, form["device_code"].ToString());
            return ++polls == 1 ? Results.BadRequest(new { error = "authorization_pending" }) :
                Results.Ok(new { access_token = bearer, token_type = "Bearer", expires_in = 120 });
        });
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        var installation = new Uri(app.Urls.Single() + "/team/");
        var result = await DeviceLogin.AuthenticateAsync(installation, (url, code) =>
        {
            Assert.Equal(new Uri(installation, "api/auth/v1/cli/approve"), url);
            Assert.Equal("TEST-CODE", code);
        }, CancellationToken.None);
        Assert.Equal(2, polls);
        Assert.Equal(bearer, result.AccessToken);
        Assert.True(result.ExpiresOn > DateTimeOffset.UtcNow);
    }

    [Fact, Trait("Category", "Integration")]
    public void OsCredentialRoundTripAndDeletion()
    {
        if (Environment.GetEnvironmentVariable("CLOUDSHELL_TEST_OS_CREDENTIALS") != "1") return;
        var saved = new SavedContext("test", new(new("https://test.example/"),
            new("test", null, "test", new string('A', 64))), null, Guid.NewGuid());
        var token = new LoginToken(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.AddMinutes(1));
        var session = new CliSession(saved);
        try
        {
            session.Write(token);
            Assert.DoesNotContain(token.AccessToken, JsonSerializer.Serialize(saved));
            Assert.Equal(token.AccessToken, new CliSession(saved).Read().AccessToken);
            var redirected = saved with { Context = saved.Context with { Installation = new("https://other.example/") } };
            Assert.ThrowsAny<Exception>(() => new CliSession(redirected).Read());
            session.Write(new(token.AccessToken, DateTimeOffset.UtcNow.AddMinutes(-1)));
            Assert.Throws<InvalidOperationException>(() => session.Read());
        }
        finally { session.Delete(); }
        Assert.ThrowsAny<Exception>(() => session.Read());
    }
}

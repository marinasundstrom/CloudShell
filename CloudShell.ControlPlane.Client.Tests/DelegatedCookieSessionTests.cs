using System.Security.Claims;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CloudShell.ControlPlane.Client.Tests;

public sealed class DelegatedCookieSessionTests
{
    [Fact]
    public async Task IsolatesLoginsForSameSubjectAndInvalidatesOnReplacementAndLogout()
    {
        using var services = Services();
        var store = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("shell").SessionStore!;
        var sessions = services.GetRequiredService<IDelegatedCookieSessions>();
        var first = await store.StoreAsync(Ticket("alice", "one"));
        var second = await store.StoreAsync(Ticket("alice", "two"));
        var original = (await store.RetrieveAsync(first))!.Principal;
        var snapshot = new ClaimsPrincipal(original.Identities.Select(i => i.Clone()));
        var other = (await store.RetrieveAsync(second))!.Principal;
        Assert.Equal("one", sessions.GetAccessToken(snapshot));
        Assert.Equal("two", sessions.GetAccessToken(other));
        Assert.True(new TenantMembership(new()
        {
            TenantId = "team",
            Members = [new() { Issuer = "directory", Subject = "alice", EnvironmentIds = ["test"] }]
        }).CanEnter(snapshot, "test"));
        var ended = sessions.GetSessionEnded(snapshot);
        await store.RenewAsync(first, Ticket("bob", "three"));
        Assert.True(ended.IsCancellationRequested);
        Assert.Throws<UnauthorizedAccessException>(() => sessions.GetAccessToken(snapshot));
        Assert.Equal("three", sessions.GetAccessToken((await store.RetrieveAsync(first))!.Principal));
        await store.RemoveAsync(second);
        await store.RenewAsync(second, Ticket("alice", "late"));
        Assert.Null(await store.RetrieveAsync(second));
        Assert.Throws<UnauthorizedAccessException>(() => sessions.GetAccessToken(other));
    }

    [Fact]
    public async Task RejectsMissingOrMismatchedSessionAndExpiredTokens()
    {
        using var services = Services();
        var store = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get("shell").SessionStore!;
        var sessions = services.GetRequiredService<IDelegatedCookieSessions>();
        var ticket = Ticket("alice", "one");
        Assert.Throws<UnauthorizedAccessException>(() => sessions.GetAccessToken(ticket.Principal));
        var key = await store.StoreAsync(ticket);
        var principal = (await store.RetrieveAsync(key))!.Principal;
        var identity = (ClaimsIdentity)principal.Identity!;
        identity.RemoveClaim(identity.FindFirst("sub")!);
        identity.AddClaim(new Claim("sub", "bob", ClaimValueTypes.String, "directory"));
        Assert.Throws<UnauthorizedAccessException>(() => sessions.GetAccessToken(principal));
        ticket.Properties.StoreTokens([new() { Name = "expires_at", Value = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O") }]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.StoreAsync(ticket));
    }

    private static AuthenticationTicket Ticket(string subject, string token)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", subject, ClaimValueTypes.String, "directory")], "shell"));
        var properties = new AuthenticationProperties { ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(15) };
        properties.StoreTokens([new() { Name = "access_token", Value = token }]);
        return new(user, properties, "shell");
    }

    private static ServiceProvider Services()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddAuthentication("shell").AddCookie("shell");
        services.AddDelegatedCookieSessions("shell");
        return services.BuildServiceProvider(validateScopes: true);
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client;

/// <summary>Server-only sign-in state for a delegated caller, independent of the originating HTTP request.</summary>
public interface IDelegatedCookieSessions
{
    string GetAccessToken(ClaimsPrincipal caller);
    /// <summary>Return the same cancellation token for the lifetime of one verified
    /// login. Each replacement or independent login must have its own token.</summary>
    CancellationToken GetSessionEnded(ClaimsPrincipal caller);
}

public static class DelegatedCookieSessionExtensions
{
    /// <summary>Keep delegated tickets on this server with a fixed lifetime and invalidate them on sign-out.</summary>
    public static IServiceCollection AddDelegatedCookieSessions(this IServiceCollection services, string scheme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        services.AddSingleton<DelegatedCookieSessions>();
        services.AddSingleton<IDelegatedCookieSessions>(sp => sp.GetRequiredService<DelegatedCookieSessions>());
        services.AddOptions<CookieAuthenticationOptions>(scheme).PostConfigure<DelegatedCookieSessions>((options, sessions) =>
        {
            if (options.SessionStore is not null)
                throw new InvalidOperationException("The delegated cookie scheme already has a ticket store.");
            options.SessionStore = sessions;
            options.SlidingExpiration = false;
        });
        return services;
    }
}

internal sealed class DelegatedCookieSessions : ITicketStore, IDelegatedCookieSessions, IDisposable
{
    private const string HandleClaim = "urn:cloudshell:delegated-session";
    private readonly Lock gate = new();
    private readonly Dictionary<string, Session> tickets = [];
    private readonly Dictionary<string, Session> handles = [];

    private sealed class Session(AuthenticationTicket ticket, DateTimeOffset expires)
    {
        public readonly byte[] Data = TicketSerializer.Default.Serialize(ticket);
        public readonly string Handle = Guid.NewGuid().ToString("N");
        public readonly DateTimeOffset Expires = expires;
        public readonly CancellationTokenSource Ended = new();
    }

    public Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Guid.NewGuid().ToString("N");
        lock (gate) Add(key, ticket);
        return Task.FromResult(key);
    }

    public Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        // A new sign-in can reuse the cookie key. Never let an old circuit follow it.
        lock (gate)
        {
            if (tickets.TryGetValue(key, out var previous))
            {
                Remove(key, previous);
                Add(key, ticket);
            }
        }
        return Task.CompletedTask;
    }

    private void Add(string key, AuthenticationTicket ticket)
    {
        var expires = ticket.Properties.ExpiresUtc ?? throw new InvalidOperationException("A ticket expiry is required.");
        if (DateTimeOffset.TryParse(ticket.Properties.GetTokenValue("expires_at"), out var tokenExpiry) && tokenExpiry < expires)
            expires = tokenExpiry;
        var remaining = expires - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
            throw new UnauthorizedAccessException("The delegated sign-in expired.");

        var session = new Session(ticket, expires);
        session.Ended.Token.UnsafeRegister(_ =>
        {
            lock (gate)
                if (tickets.GetValueOrDefault(key) == session)
                    Remove(key, session);
        }, null);
        tickets.Add(key, session);
        handles.Add(session.Handle, session);
        session.Ended.CancelAfter(remaining);
    }

    public Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        lock (gate)
        {
            if (!tickets.TryGetValue(key, out var session) || !Active(session))
                return Task.FromResult<AuthenticationTicket?>(null);

            var ticket = TicketSerializer.Default.Deserialize(session.Data)!;
            var identity = (ClaimsIdentity)ticket.Principal.Identity!;
            foreach (var claim in identity.FindAll(HandleClaim).ToArray())
                identity.RemoveClaim(claim);
            identity.AddClaim(new Claim(HandleClaim, session.Handle));
            return Task.FromResult<AuthenticationTicket?>(ticket);
        }
    }

    public Task RemoveAsync(string key)
    {
        lock (gate)
            if (tickets.TryGetValue(key, out var session))
                Remove(key, session);
        return Task.CompletedTask;
    }

    private void Remove(string key, Session session)
    {
        tickets.Remove(key);
        handles.Remove(session.Handle);
        _ = session.Ended.CancelAsync();
    }

    private static bool Active(Session session) =>
        !session.Ended.IsCancellationRequested && session.Expires > DateTimeOffset.UtcNow;

    private Session Find(ClaimsPrincipal caller)
    {
        lock (gate)
        {
            if (caller.Identities.ToArray() is [{ IsAuthenticated: true } identity] &&
                identity.FindAll(HandleClaim).ToArray() is [var handle] &&
                handles.TryGetValue(handle.Value, out var session) && Active(session))
            {
                var signedIn = TicketSerializer.Default.Deserialize(session.Data)!.Principal;
                var subject = signedIn.FindFirst(ClaimTypes.NameIdentifier) ?? signedIn.FindFirst("sub");
                if (subject != null && identity.Claims.Any(c => c.Type == subject.Type &&
                    c.Issuer == subject.Issuer && c.Value == subject.Value))
                    return session;
            }
        }
        throw new UnauthorizedAccessException("An active delegated sign-in is required.");
    }

    public CancellationToken GetSessionEnded(ClaimsPrincipal caller) => Find(caller).Ended.Token;

    public string GetAccessToken(ClaimsPrincipal caller) =>
        TicketSerializer.Default.Deserialize(Find(caller).Data)!.Properties.GetTokenValue("access_token")
        ?? throw new UnauthorizedAccessException("The sign-in has no access token.");

    public void Dispose()
    {
        lock (gate)
        {
            foreach (var session in tickets.Values)
                _ = session.Ended.CancelAsync();
            tickets.Clear();
            handles.Clear();
        }
    }
}

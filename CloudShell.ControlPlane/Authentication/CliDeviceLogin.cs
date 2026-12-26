using CloudShell.Abstractions.ControlPlane;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net;
using System.Security.Cryptography;

namespace CloudShell.ControlPlane.Authentication;

internal static class CliDeviceLogin
{
    internal static void MapCliLogin(this IEndpointRouteBuilder endpoints)
    {
        if (endpoints.ServiceProvider.GetService<InstallationDirectory>() is null) return;
        var options = endpoints.ServiceProvider.GetRequiredService<IOptions<CloudShellAuthenticationOptions>>().Value;
        if (!options.CliLogin.Enabled) return;
        var external = !string.IsNullOrWhiteSpace(options.CliLogin.ClientId);
        if (external && (!options.ServiceBearer.Enabled || string.IsNullOrWhiteSpace(options.ServiceBearer.Authority)))
            throw new InvalidOperationException("External CLI login requires a service bearer authority.");
        if (!external && (!options.BuiltInAuthority.Enabled || !options.Mode.Equals("Identity", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Built-in CLI login requires Identity and the built-in authority.");

        var login = external
            ? new CloudShellLogin(options.CliLogin.ClientId!, options.ServiceBearer.Authority, options.CliLogin.Scope)
            : new CloudShellLogin("cloudshell-cli", null, "ControlPlane.Access");
        var api = endpoints.MapGroup("/api/auth/v1/cli").ExcludeFromDescription();
        api.MapGet("", () => login).AllowAnonymous();
        if (external) return;

        var grants = new DeviceGrants();
        api.MapPost("/device", async (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!http.Request.HasFormContentType) return Error("invalid_request");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form["client_id"] != login.ClientId || form["scope"] != login.Scope) return Error("invalid_client");
            return grants.Start();
        }).AllowAnonymous();

        api.MapPost("/token", async (HttpContext http, UserManager<IdentityUser> users, BuiltInAuthorityTokenService authority) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!http.Request.HasFormContentType) return Error("invalid_request");
            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            if (form["client_id"] != login.ClientId || form["grant_type"] != "urn:ietf:params:oauth:grant-type:device_code")
                return Error("invalid_request");
            var (error, approved) = grants.Redeem(form["device_code"].ToString());
            if (approved is null) return Error(error!);
            var user = await users.FindByIdAsync(approved.UserId);
            if (user is null || user.SecurityStamp != approved.Stamp || users.SupportsUserLockout && await users.IsLockedOutAsync(user))
                return Error("access_denied");
            return await BuiltInAuthorityEndpointExtensions.IssueUserTokenAsync(user, users, options, authority, [login.Scope]);
        }).AllowAnonymous();

        api.MapMethods("/approve", ["GET", "POST"], async (HttpContext http, IAntiforgery csrf, SignInManager<IdentityUser> signIn) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'";
            var cookie = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if (cookie.Principal is null || await signIn.ValidateSecurityStampAsync(cookie.Principal) is not { } user)
                return Results.Unauthorized();
            if (HttpMethods.IsPost(http.Request.Method))
            {
                if (!await csrf.IsRequestValidAsync(http)) return Results.BadRequest();
                var form = await http.Request.ReadFormAsync(http.RequestAborted);
                if (!grants.Decide(form["code"].ToString(), form["decision"] == "approve" ? new(user.Id, user.SecurityStamp) : null))
                    return Results.Text("Code unavailable or expired. Start a new CLI login.", statusCode: 400);
                return Results.Text("Decision recorded. Return to your terminal.");
            }
            var tokens = csrf.GetAndStoreTokens(http);
            return Results.Content($"""
                <!doctype html><html lang="en"><meta charset="utf-8"><title>CloudShell CLI sign-in</title>
                <main><h1>Sign in to CloudShell CLI</h1>
                <p>Signed in as <strong>{WebUtility.HtmlEncode(user.UserName)}</strong>.</p>
                <p>Approval gives the CLI your Control Plane permissions. Only enter a code from a terminal you control.</p>
                <form method="post">
                <input type="hidden" name="{WebUtility.HtmlEncode(tokens.FormFieldName)}" value="{WebUtility.HtmlEncode(tokens.RequestToken)}">
                <label>Code from your terminal <input name="code" required autocomplete="off" autofocus></label>
                <button name="decision" value="deny">Deny</button>
                <button name="decision" value="approve">Approve sign-in</button></form></main></html>
                """, "text/html");
        }).RequireAuthorization();
    }

    private static IResult Error(string error) => Results.Json(new { error }, statusCode: 400);

    private sealed record Approval(string UserId, string? Stamp);
    private sealed class DeviceGrants
    {
        private sealed class Grant(string code, DateTimeOffset expires)
        {
            public string Code => code;
            public DateTimeOffset Expires => expires;
            public DateTimeOffset NextPoll;
            public bool Decided;
            public Approval? Approval;
        }

        private readonly Lock gate = new();
        private readonly Dictionary<string, Grant> pending = [];

        public IResult Start()
        {
            lock (gate)
            {
                var now = DateTimeOffset.UtcNow;
                foreach (var key in pending.Where(p => p.Value.Expires <= now).Select(p => p.Key).ToArray())
                    pending.Remove(key);
                if (pending.Count >= 256) return Results.StatusCode(429);
                var device = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                string code;
                do code = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10);
                while (pending.Values.Any(p => p.Code == code));
                pending.Add(device, new(code, now.AddMinutes(5)));
                return Results.Ok(new { device_code = device, user_code = code.Insert(5, "-"), expires_in = 300, interval = 3 });
            }
        }

        public bool Decide(string code, Approval? approval)
        {
            lock (gate)
            {
                var normalized = code.Trim().Replace("-", "").ToUpperInvariant();
                var grant = pending.Values.FirstOrDefault(p => p.Code == normalized);
                if (grant is null || grant.Decided || grant.Expires <= DateTimeOffset.UtcNow) return false;
                grant.Decided = true;
                grant.Approval = approval;
                return true;
            }
        }

        public (string? Error, Approval? Approved) Redeem(string device)
        {
            lock (gate)
            {
                var now = DateTimeOffset.UtcNow;
                if (!pending.TryGetValue(device, out var grant) || grant.Expires <= now) return ("expired_token", null);
                if (grant.NextPoll > now) return ("slow_down", null);
                grant.NextPoll = now.AddSeconds(3);
                if (!grant.Decided) return ("authorization_pending", null);
                pending.Remove(device);
                return grant.Approval is null ? ("access_denied", null) : (null, grant.Approval);
            }
        }
    }
}

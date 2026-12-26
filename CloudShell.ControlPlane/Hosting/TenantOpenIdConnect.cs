using CloudShell.Abstractions.Authentication;
using Microsoft.AspNetCore.Mvc;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace CloudShell.ControlPlane.Hosting;

/// <summary>Separate the short-lived external proof from the CloudShell application cookie.</summary>
public static class TenantOpenIdConnect
{
    public const string Callback = "/signin-tenant";
    private const string Start = "/account/provider";
    private const string Ownership = "/account/ownership";
    private const string TransferChallenge = "tenant-transfer";
    private const string Recovery = "/account/owner-recovery";
    private const string RecoveryChallenge = "tenant-owner-recovery";
    private const string AuthTime = "tenant-owner-auth-time";

    private static bool IsOwnerChallenge(AuthenticationProperties? properties) =>
        properties is not null && (properties.Items.ContainsKey(TransferChallenge) ||
            properties.Items.ContainsKey(RecoveryChallenge));

    private const string Complete = "/account/provider-complete";
    private const string SignupProof = "CloudShell.SignupProof";

    public static void AddTenantProvider(this WebApplicationBuilder builder, TenantIdentityProvider provider, bool signup)
    {
        var config = builder.Configuration.GetRequiredSection("Authentication:OpenIdConnect");
        var origin = new Uri(builder.Configuration["CloudShell:TenantSignup:PublicOrigin"] ?? throw new InvalidOperationException());
        if (origin is not { IsAbsoluteUri: true, UserInfo: "", AbsolutePath: "/", Query: "", Fragment: "" } ||
            origin.Scheme != "https" && !(origin.Scheme == "http" && origin.IsLoopback))
            throw new InvalidOperationException("Tenant sign-in requires HTTPS.");
        if (!signup)
        {
            builder.Services.PostConfigure<SecurityStampValidatorOptions>(options =>
            {
                var previous = options.OnRefreshingPrincipal;
                options.OnRefreshingPrincipal = async context =>
                {
                    if (previous is not null) await previous(context);
                    if (context.CurrentPrincipal?.FindFirst(ExternalOwnerTransfers.SessionClaim) is { } session &&
                        context.NewPrincipal?.Identity is ClaimsIdentity identity &&
                        context.CurrentPrincipal.FindFirstValue(ClaimTypes.NameIdentifier) == identity.FindFirst(ClaimTypes.NameIdentifier)?.Value)
                        identity.AddClaim(session.Clone());
                };
            });
        }
        var proofScheme = signup ? SignupProof : TenantIdentityProvider.Proof;
        // Hosts sharing protection keys must not accept proof issued for another client or tenant.
        var binding = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            provider.Authority, provider.ClientId, origin.AbsoluteUri, builder.Configuration["CloudShell:EnvironmentAccess:TenantId"]
        });
        builder.Services.AddAuthentication()
            .AddCookie(proofScheme, cookie =>
            {
                cookie.Cookie.Name = "." + proofScheme;
                cookie.Cookie.SecurePolicy = origin.Scheme == "https" ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
                cookie.ExpireTimeSpan = TimeSpan.FromMinutes(5);
                cookie.SlidingExpiration = false;
                cookie.Events.OnSigningIn = context =>
                {
                    context.Properties.Items["tenant-binding"] = binding;
                    return Task.CompletedTask;
                };
                cookie.Events.OnValidatePrincipal = context =>
                {
                    if (!context.Properties.Items.TryGetValue("tenant-binding", out var value) || value != binding)
                        context.RejectPrincipal();
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(TenantIdentityProvider.Scheme, oidc =>
            {
                oidc.Authority = provider.Authority;
                oidc.ClientId = provider.ClientId;
                oidc.ClientSecret = config["ClientSecret"];
                oidc.RequireHttpsMetadata = config.GetValue("RequireHttpsMetadata", true);
                oidc.CallbackPath = Callback;
                oidc.SignInScheme = proofScheme;
                oidc.ResponseType = "code";
                oidc.ResponseMode = "form_post";
                oidc.UsePkce = true;
                oidc.SaveTokens = false;
                oidc.MapInboundClaims = false;
                oidc.Scope.Clear();
                oidc.Scope.Add("openid");
                oidc.Scope.Add("profile");
                oidc.Scope.Add("email");
                oidc.Events.OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri = new Uri(origin, Callback).AbsoluteUri;
                    if (!signup && IsOwnerChallenge(context.Properties))
                    {
                        context.ProtocolMessage.Prompt = "login";
                        context.ProtocolMessage.SetParameter("max_age", "0");
                    }
                    return Task.CompletedTask;
                };
                oidc.Events.OnTokenValidated = context =>
                {
                    var principal = context.Principal;
                    if (context.SecurityToken.Issuer != provider.Authority || principal is null ||
                        provider.Login(principal) is null || signup && provider.VerifiedEmail(principal) is null)
                    {
                        context.Fail("Tenant verification failed.");
                        return Task.CompletedTask;
                    }
                    if (!signup && IsOwnerChallenge(context.Properties) &&
                        principal.FindAll("auth_time").ToArray() is [var time])
                        context.Properties!.Items[AuthTime] = time.Value;
                    // Never import IdP roles, permissions, groups or other claims into the portal.
                    context.Principal = new ClaimsPrincipal(new ClaimsIdentity(principal.Claims.Where(c =>
                        c.Type is "sub" or "email" or "email_verified"), proofScheme));
                    return Task.CompletedTask;
                };
                oidc.Events.OnTicketReceived = async context =>
                {
                    if (!IsOwnerChallenge(context.Properties)) return;
                    // Neither owner operation may issue an enrollment proof or sign in another account.
                    context.HandleResponse();
                    var items = context.Properties!.Items;
                    var recovery = items.TryGetValue(RecoveryChallenge, out var challenge);
                    var destination = (recovery ? Recovery : Ownership) + "?failed=1";
                    if (!signup && context.Principal is { } principal && items.TryGetValue(AuthTime, out var time) &&
                        long.TryParse(time, out var seconds))
                    {
                        var services = context.HttpContext.RequestServices;
                        if (recovery && challenge is not null)
                        {
                            if (await services.GetRequiredService<IExternalOwnerRecovery>().CompleteRecoveryAsync(
                                challenge, principal, seconds, context.HttpContext.RequestAborted))
                            {
                                await context.HttpContext.SignOutAsync(TenantIdentityProvider.Proof);
                                await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                                destination = "/account/login?recovered=1";
                            }
                        }
                        else if (items.TryGetValue(TransferChallenge, out var transfer) && transfer is not null &&
                            services.GetRequiredService<ExternalOwnerTransfers>().Verify(transfer, principal, seconds))
                            destination = Ownership;
                    }
                    context.Response.Redirect(destination);
                };
                oidc.Events.OnRemoteFailure = context =>
                {
                    context.HandleResponse();
                    var destination = context.Properties?.Items.ContainsKey(RecoveryChallenge) == true ? Recovery :
                        IsOwnerChallenge(context.Properties) ? Ownership : signup ? "/account/signup" : "/account/login";
                    context.Response.Redirect(destination + "?failed=1");
                    return Task.CompletedTask;
                };
            });
    }

    public static void MapTenantProvider(this WebApplication app, bool signup = false)
    {
        if (!signup && app.Services.GetService<TenantIdentityProvider>() is null) return;
        app.MapGet(Start, async (HttpContext http) =>
        {
            await http.SignOutAsync(signup ? SignupProof : TenantIdentityProvider.Proof);
            var properties = new AuthenticationProperties { RedirectUri = signup ? "/account/signup" : Complete };
            if (!signup && http.Request.Query["returnUrl"].ToString() is { } path &&
                Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult.IsLocalUrl(path))
                properties.RedirectUri += "?returnUrl=" + Uri.EscapeDataString(path);
            await http.ChallengeAsync(TenantIdentityProvider.Scheme, properties);
        }).AllowAnonymous();
        if (signup) return;
        app.MapGet(Complete, SignInAsync).AllowAnonymous();
        app.MapPost(Ownership + "/verify", BeginTransferAsync).RequireAuthorization();
        app.MapPost(Recovery + "/verify", BeginRecoveryAsync).AllowAnonymous();
    }

    private static async Task<IResult> BeginRecoveryAsync([FromForm] string? intent,
        IExternalOwnerRecovery recovery, CancellationToken token)
    {
        if (intent != "recover" || await recovery.BeginRecoveryAsync(token) is not { } challenge)
            return Results.Redirect(Recovery + "?failed=1");
        var properties = new AuthenticationProperties { RedirectUri = Recovery };
        properties.Items[RecoveryChallenge] = challenge;
        return Results.Challenge(properties, [TenantIdentityProvider.Scheme]);
    }

    private static async Task<IResult> BeginTransferAsync([FromForm] string? memberEmail,
        IExternalTenantOwnership ownership, CancellationToken token)
    {
        if (await ownership.BeginAsync(memberEmail ?? "", token) is not { } challenge)
            return Results.Redirect(Ownership + "?failed=1");
        var properties = new AuthenticationProperties { RedirectUri = Ownership };
        properties.Items[TransferChallenge] = challenge;
        return Results.Challenge(properties, [TenantIdentityProvider.Scheme]);
    }

    public static async Task<ClaimsPrincipal?> SignupProofAsync(HttpContext context) =>
        (await context.AuthenticateAsync(SignupProof)).Principal;

    private static async Task<IResult> SignInAsync(HttpContext http, TenantIdentityProvider provider,
        UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn, EnvironmentAdmission admission)
    {
        var principal = (await http.AuthenticateAsync(TenantIdentityProvider.Proof)).Principal;
        if (principal is null || provider.Login(principal) is not { } link)
            return Results.Redirect("/account/login?failed=1");
        var user = await users.FindByLoginAsync(link.LoginProvider, link.ProviderKey);
        if (user is null && provider.VerifiedEmail(principal) is not null)
            return Results.Redirect("/account/invitation");
        await http.SignOutAsync(TenantIdentityProvider.Proof);
        if (user is not { EmailConfirmed: true } || await users.IsLockedOutAsync(user) ||
            !await signIn.CanSignInAsync(user)) return Results.Redirect("/account/login?failed=1");
        var local = await signIn.CreateUserPrincipalAsync(user);
        if (!admission.Allows(local)) return Results.Redirect("/account/login?failed=1");
        // Correlation only. The session identifier confers no permissions.
        ((ClaimsIdentity)local.Identity!).AddClaim(new(ExternalOwnerTransfers.SessionClaim, Guid.NewGuid().ToString("N")));
        await http.SignInAsync(IdentityConstants.ApplicationScheme, local);
        var target = http.Request.Query["returnUrl"].ToString();
        return Results.LocalRedirect(Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult.IsLocalUrl(target) ? target : "/");
    }
}

using CloudShell.Abstractions.Authentication;
using Microsoft.AspNetCore.Mvc;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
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
    private const string Methods = "/account/sign-in-methods";
    private const string LinkChallenge = "tenant-link";
    private const string LinkedStart = "/account/linked-provider";
    private const string LinkedComplete = "/account/linked-complete";
    internal const string LinkedProof = "CloudShell.LinkedProof";
    private const string Start = "/account/provider";
    private const string Ownership = "/account/ownership";
    private const string TransferChallenge = "tenant-transfer";
    private const string Recovery = "/account/owner-recovery";
    private const string RecoveryChallenge = "tenant-owner-recovery";
    private const string AuthTime = "tenant-owner-auth-time";

    private static bool IsVerification(AuthenticationProperties? properties) =>
        properties is not null && (properties.Items.ContainsKey(TransferChallenge) ||
            properties.Items.ContainsKey(RecoveryChallenge) || properties.Items.ContainsKey(LinkChallenge));

    private const string Complete = "/account/provider-complete";
    private const string OriginalComplete = "/account/original-complete";
    private const string SignupProof = "CloudShell.SignupProof";

    public static void AddTenantProvider(this WebApplicationBuilder builder, TenantIdentityProvider provider, bool signup)
    {
        AddProvider(builder, provider, signup, linked: false, configureSession: !signup);
    }

    internal static void AddLinkedProvider(this WebApplicationBuilder builder, TenantIdentityProvider provider, bool configureSession, bool enroll)
    {
        AddProvider(builder, provider, signup: false, linked: true, configureSession, enroll);
    }

    private static void AddProvider(WebApplicationBuilder builder, TenantIdentityProvider provider, bool signup,
        bool linked, bool configureSession, bool enroll = false)
    {
        var config = builder.Configuration.GetRequiredSection(linked ? "Authentication:LinkedOpenIdConnect" : "Authentication:OpenIdConnect");
        var callback = linked ? "/signin-tenant-linked" : Callback;
        var origin = new Uri(builder.Configuration["CloudShell:TenantSignup:PublicOrigin"] ?? throw new InvalidOperationException());
        if (origin is not { IsAbsoluteUri: true, UserInfo: "", AbsolutePath: "/", Query: "", Fragment: "" } ||
            origin.Scheme != "https" && !(origin.Scheme == "http" && origin.IsLoopback))
            throw new InvalidOperationException("Tenant sign-in requires HTTPS.");
        if (configureSession)
        {
            builder.Services.PostConfigure<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme, options =>
            {
                var previous = options.Events.OnSigningIn;
                options.Events.OnSigningIn = async context =>
                {
                    await previous(context);
                    if (context.Principal?.Identity is ClaimsIdentity identity &&
                        !identity.HasClaim(c => c.Type == ExternalOwnerTransfers.SessionClaim))
                        identity.AddClaim(new(ExternalOwnerTransfers.SessionClaim, Guid.NewGuid().ToString("N")));
                };
            });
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
        var proofScheme = linked ? LinkedProof : signup ? SignupProof : TenantIdentityProvider.Proof;
        // Hosts sharing protection keys must not accept proof issued for another client or tenant.
        var binding = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            provider.Authority, provider.ClientId, origin.AbsoluteUri, builder.Configuration["CloudShell:EnvironmentAccess:TenantId"],
            enroll ? "enrollment" : "sign-in"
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
            .AddOpenIdConnect(linked ? TenantLinkChallenges.Scheme : TenantIdentityProvider.Scheme, oidc =>
            {
                oidc.Authority = provider.Authority;
                oidc.ClientId = provider.ClientId;
                oidc.ClientSecret = config["ClientSecret"];
                oidc.RequireHttpsMetadata = config.GetValue("RequireHttpsMetadata", true);
                oidc.CallbackPath = callback;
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
                    context.ProtocolMessage.RedirectUri = new Uri(origin, callback).AbsoluteUri;
                    if (!signup && IsVerification(context.Properties))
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
                    if (!signup && IsVerification(context.Properties) &&
                        principal.FindAll("auth_time").ToArray() is [var time])
                        context.Properties!.Items[AuthTime] = time.Value;
                    // Never import IdP roles, permissions, groups or other claims into the portal.
                    context.Principal = new ClaimsPrincipal(new ClaimsIdentity(principal.Claims.Where(c =>
                        c.Type is "sub" or "email" or "email_verified"), proofScheme));
                    return Task.CompletedTask;
                };
                oidc.Events.OnTicketReceived = async context =>
                {
                    if (!IsVerification(context.Properties)) return;
                    // Verification must never issue an enrollment proof or replace the active session.
                    context.HandleResponse();
                    var items = context.Properties!.Items;
                    if (items.TryGetValue(LinkChallenge, out var link))
                    {
                        await CompleteLinkAsync(context, linked, link);
                        return;
                    }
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
                                // The original proof cookie handler is absent after provider retirement.
                                var schemes = services.GetRequiredService<IAuthenticationSchemeProvider>();
                                foreach (var proof in new[] { TenantIdentityProvider.Proof, LinkedProof })
                                    if (await schemes.GetSchemeAsync(proof) is not null)
                                        await context.HttpContext.SignOutAsync(proof);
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
                    var destination = context.Properties?.Items.ContainsKey(LinkChallenge) == true ? Methods :
                        context.Properties?.Items.ContainsKey(RecoveryChallenge) == true ? Recovery :
                        IsVerification(context.Properties) ? Ownership : signup ? "/account/signup" : "/account/login";
                    context.Response.Redirect(destination + "?failed=1");
                    return Task.CompletedTask;
                };
            });
    }

    public static void MapTenantProvider(this WebApplication app, bool signup = false)
    {
        if (!signup && app.Services.GetService<TenantLinkChallenges>() is not null)
        {
            app.MapPost(Methods + "/verify", BeginLinkAsync).RequireAuthorization();
            app.MapGet(LinkedStart, (HttpContext http) => StartSignInAsync(http, false, true)).AllowAnonymous();
            app.MapGet(LinkedComplete, LinkedSignInAsync).AllowAnonymous();
        }
        if (!signup && app.Services.GetService<TenantIdentityProvider>() is null) return;
        var enrollment = signup ? null : app.Services.GetService<TenantEnrollment>();
        app.MapGet(Start, (HttpContext http) => StartSignInAsync(http, signup, enrollment is not null)).AllowAnonymous();
        if (signup) return;
        if (enrollment is null) app.MapGet(Complete, SignInAsync).AllowAnonymous();
        else
        {
            app.MapGet(Complete, LinkedSignInAsync).AllowAnonymous();
            if (!enrollment.OriginalRetired)
            {
                app.MapGet("/account/original-provider", (HttpContext http) =>
                    StartSignInAsync(http, false, false, original: true)).AllowAnonymous();
                app.MapGet(OriginalComplete, SignInAsync).AllowAnonymous();
            }
        }
        app.MapPost(Ownership + "/verify", BeginTransferAsync).RequireAuthorization();
        app.MapPost(Recovery + "/verify", BeginRecoveryAsync).AllowAnonymous();
    }

    private static async Task StartSignInAsync(HttpContext http, bool signup, bool linked, bool original = false)
    {
        await http.SignOutAsync(linked ? LinkedProof : signup ? SignupProof : TenantIdentityProvider.Proof);
        var properties = new AuthenticationProperties { RedirectUri = original ? OriginalComplete : linked ? LinkedComplete : signup ? "/account/signup" : Complete };
        if (!signup && http.Request.Query["returnUrl"].ToString() is { } path &&
            Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult.IsLocalUrl(path))
            properties.RedirectUri += "?returnUrl=" + Uri.EscapeDataString(path);
        await http.ChallengeAsync(linked ? TenantLinkChallenges.Scheme : TenantIdentityProvider.Scheme, properties);
    }

    private static AuthenticationProperties LinkProperties(string challenge) =>
        new() { RedirectUri = Methods, Items = { [LinkChallenge] = challenge } };

    private static async Task<IResult> BeginLinkAsync(ITenantSignInMethods manager, [FromForm] string? intent,
        [FromForm] string? password)
    {
        if (intent == "migrate")
        {
            if (await manager.BeginMigrationAsync() is not { } migration)
                return Results.Redirect(Methods + "?failed=1");
            return Results.Challenge(LinkProperties(migration), [TenantIdentityProvider.Scheme]);
        }
        var remove = intent == "remove";
        if (intent is not ("add" or "remove") || await manager.GetMethodsAsync() is not { } methods ||
            await manager.BeginLinkAsync(remove, password) is not { } challenge)
            return Results.Redirect(Methods + "?failed=1");
        if (methods.UsesPassword && remove) return Results.Redirect(Methods);
        return Results.Challenge(LinkProperties(challenge),
            [methods.UsesPassword ? TenantLinkChallenges.Scheme : TenantIdentityProvider.Scheme]);
    }

    private static async Task CompleteLinkAsync(TicketReceivedContext context, bool linked, string? challenge)
    {
        var links = context.HttpContext.RequestServices.GetRequiredService<TenantLinkChallenges>();
        if (challenge is not null && context.Principal is { } principal &&
            context.Properties!.Items.TryGetValue(AuthTime, out var time) && long.TryParse(time, out var seconds))
        {
            var more = false;
            var verified = linked ? links.VerifyAdditional(challenge, principal, seconds)
                : links.VerifyPrimary(challenge, principal, seconds, out more);
            if (verified)
            {
                if (more) await context.HttpContext.ChallengeAsync(TenantLinkChallenges.Scheme, LinkProperties(challenge));
                else context.Response.Redirect(Methods);
                return;
            }
        }
        context.Response.Redirect(Methods + "?failed=1");
    }

    private static async Task<IResult> LinkedSignInAsync(HttpContext http, TenantLinkChallenges links,
        UserManager<IdentityUser> users, SignInManager<IdentityUser> signIn, EnvironmentAdmission admission)
    {
        var principal = (await http.AuthenticateAsync(LinkedProof)).Principal;
        if (principal is null || links.Login(principal) is not { } login)
            return Results.Redirect("/account/login?failed=1");
        var user = await users.FindByLoginAsync(login.LoginProvider, login.ProviderKey);
        if (user is null && http.RequestServices.GetService<TenantEnrollment>() is not null &&
            links.Additional.VerifiedEmail(principal) is not null)
            return Results.Redirect("/account/invitation");
        await http.SignOutAsync(LinkedProof);
        return await AdmitAsync(http, users, signIn, admission, user, login);
    }

    private static async Task<IResult> BeginRecoveryAsync([FromForm] string? intent,
        IExternalOwnerRecovery recovery, CancellationToken token)
    {
        if (intent != "recover" || await recovery.BeginRecoveryAsync(token) is not { } challenge)
            return Results.Redirect(Recovery + "?failed=1");
        var properties = new AuthenticationProperties { RedirectUri = Recovery };
        properties.Items[RecoveryChallenge] = challenge;
        return Results.Challenge(properties, [ExternalOwnerTransfers.SchemeFor(challenge)]);
    }

    private static async Task<IResult> BeginTransferAsync([FromForm] string? memberEmail,
        IExternalTenantOwnership ownership, CancellationToken token)
    {
        if (await ownership.BeginAsync(memberEmail ?? "", token) is not { } challenge)
            return Results.Redirect(Ownership + "?failed=1");
        var properties = new AuthenticationProperties { RedirectUri = Ownership };
        properties.Items[TransferChallenge] = challenge;
        return Results.Challenge(properties, [ExternalOwnerTransfers.SchemeFor(challenge)]);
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
        if (user is null && http.RequestServices.GetService<TenantEnrollment>() is null && provider.VerifiedEmail(principal) is not null)
            return Results.Redirect("/account/invitation");
        await http.SignOutAsync(TenantIdentityProvider.Proof);
        return await AdmitAsync(http, users, signIn, admission, user, link);
    }

    private static async Task<IResult> AdmitAsync(HttpContext http, UserManager<IdentityUser> users,
        SignInManager<IdentityUser> signIn, EnvironmentAdmission admission, IdentityUser? user, UserLoginInfo login)
    {
        if (user is not { EmailConfirmed: true } || await users.IsLockedOutAsync(user) ||
            !await signIn.CanSignInAsync(user)) return Results.Redirect("/account/login?failed=1");
        var local = await signIn.CreateUserPrincipalAsync(user);
        // A migration or unlink may have committed between login lookup and principal creation.
        if (!(await users.GetLoginsAsync(user)).Any(l => l.LoginProvider == login.LoginProvider &&
            l.ProviderKey == login.ProviderKey) || !admission.Allows(local))
            return Results.Redirect("/account/login?failed=1");
        await http.SignInAsync(IdentityConstants.ApplicationScheme, local);
        var target = http.Request.Query["returnUrl"].ToString();
        return Results.LocalRedirect(Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult.IsLocalUrl(target) ? target : "/");
    }
}

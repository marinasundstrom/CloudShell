using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.RateLimiting;
using System.Net;
using System.Net.Mail;

namespace CloudShell.Host.Setup;

// Serve only enrollment until a fresh assignment has been published.
internal static class TenantSignupServer
{
    private static Func<string, string, Task> CreateDelivery(IConfiguration config)
    {
        var origin = new Uri(config["PublicOrigin"]!);
        var smtp = config.GetRequiredSection("Smtp");
        var from = new MailAddress(smtp["From"] ?? throw new InvalidOperationException());
        var host = smtp["Host"] ?? throw new InvalidOperationException();
        var port = smtp.GetValue("Port", 587);
        var username = smtp["Username"];
        var password = smtp["Password"];
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535 ||
            string.IsNullOrEmpty(username) != string.IsNullOrEmpty(password))
            throw new InvalidOperationException("Invalid mail delivery settings.");

        async Task Deliver(string email, string code)
        {
            using var client = new SmtpClient(host, port)
            {
                EnableSsl = !(IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address) && username is null),
                UseDefaultCredentials = false
            };
            if (!string.IsNullOrEmpty(username)) client.Credentials = new NetworkCredential(username, password);
            using var message = new MailMessage(from, new MailAddress(email))
            {
                BodyTransferEncoding = System.Net.Mime.TransferEncoding.SevenBit,
                Subject = "Verify your CloudShell tenant",
                Body = $"Enter this code at {origin.Authority} within 10 minutes to create your tenant:\r\n\r\n{code}\r\n\r\n" +
                    "Do not share this code. If you did not request a tenant, ignore this email."
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await client.SendMailAsync(message, timeout.Token);
        }
        return Deliver;
    }

    internal static async Task<bool> RunAsync(string[] args, CloudShellInstallationSetup setup)
    {
        setup.ValidateSignup();
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
        var config = builder.Configuration.GetRequiredSection("CloudShell:TenantSignup");
        var origin = new Uri(config["PublicOrigin"] ?? throw new InvalidOperationException());
        if (origin is not { IsAbsoluteUri: true, UserInfo: "", AbsolutePath: "/", Query: "", Fragment: "" } ||
            origin.Scheme != "https" && !(origin.Scheme == "http" && origin.IsLoopback))
            throw new InvalidOperationException("Signup requires HTTPS.");
        var provider = setup.SignupProvider;
        if (provider is not null) builder.AddTenantProvider(provider, signup: true);
        var deliver = provider is null ? CreateDelivery(config) : null;

        builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = 8192);
        builder.Services.AddRazorComponents();
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddFixedWindowLimiter("signup", limiter =>
            {
                limiter.PermitLimit = 30;
                limiter.Window = TimeSpan.FromMinutes(1);
            });
        });
        await using var app = builder.Build();
        var ready = false;
        app.Use(async (http, next) =>
        {
            var request = http.Request;
            var expected = origin.GetLeftPart(UriPartial.Authority);
            if (!expected.Equals($"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase) ||
                origin.IsLoopback && (http.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote)) ||
                HttpMethods.IsPost(request.Method) && request.Headers.Origin != expected &&
                    !(provider is not null && request.Path == TenantOpenIdConnect.Callback))
            {
                http.Response.StatusCode = 403;
                return;
            }
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'";
            http.Response.Headers["Referrer-Policy"] = "same-origin";
            await next();
        });
        if (provider is not null)
        {
            app.UseAuthentication();
            app.MapTenantProvider(signup: true);
        }
        app.UseRateLimiter();
        IResult Page(string? challenge = null, string? error = null, string? email = null) =>
            new RazorComponentResult<TenantSignupPage>(new { Challenge = challenge, Error = error, Ready = ready, External = provider is not null, Email = email });
        app.MapGet("/", () => Results.Redirect("/account/signup"));
        app.MapGet("/account/signup", async (HttpContext http) =>
        {
            if (provider is null) return Page();
            if (http.Request.Query.ContainsKey("failed"))
                return Page(error: "Sign in with a provider account that has a verified email.");
            var proof = await TenantOpenIdConnect.SignupProofAsync(http);
            return Page(email: proof is null ? null : provider.VerifiedEmail(proof));
        });
        app.MapPost("/account/signup", async (HttpContext http) =>
        {
            if (!http.Request.HasFormContentType) return Results.BadRequest();
            try
            {
                var form = await http.Request.ReadFormAsync();
                if (provider is not null)
                {
                    if (form["action"] != "create" || await TenantOpenIdConnect.SignupProofAsync(http) is not { } proof ||
                        !await setup.CompleteExternalSignupAsync(proof))
                        return Page(error: "Sign in again with a verified account.");
                }
                else
                {
                    if (form["action"] == "send")
                    {
                        var challenge = await setup.RequestSignupAsync(form["email"].ToString().Trim(), deliver!);
                        return challenge is null ? Page(error: "Check your email address and wait a minute before requesting another code.")
                            : Page(challenge);
                    }
                    if (form["action"] != "verify") return Results.BadRequest();
                    var secret = form["password"].ToString();
                    if (secret != form["confirm"] || secret.Length is < 12 or > 256 || !secret.Any(char.IsAsciiDigit) ||
                        !secret.Any(char.IsAsciiLetterLower) || !secret.Any(char.IsAsciiLetterUpper) || secret.All(char.IsAsciiLetterOrDigit))
                        return Page(form["challenge"], "Choose a password that meets all the requirements and enter it twice.");
                    if (!await setup.CompleteSignupAsync(form["challenge"].ToString(), form["code"].ToString().Trim(), secret))
                        return Page(error: "The code is invalid or expired. Request a new code.");
                }
                ready = true;
                http.Response.OnCompleted(() =>
                {
                    app.Lifetime.StopApplication();
                    return Task.CompletedTask;
                });
                return Page();
            }
            catch (Exception)
            {
                return Page(error: "Signup could not finish. Retry with the same email address or contact your service administrator.");
            }
        }).RequireRateLimiting("signup");
        await app.StartAsync();
        Console.WriteLine($"Tenant signup is open at {origin}account/signup");
        await app.WaitForShutdownAsync();
        return ready;
    }
}

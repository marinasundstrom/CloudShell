using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Http.HttpResults;
using System.Net;
using System.Security.Cryptography;

namespace CloudShell.Host.Setup;

// A short-lived server, separate from the public host, its middleware, providers and authentication.
internal static class ServerSetup
{
    internal static async Task<bool> RunAsync(CloudShellInstallationSetup setup)
    {
        using (setup.Acquire()) { }
        var pending = setup.PendingPlan;
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var session = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var keyFile = Path.Combine(Path.GetTempPath(), $"cloudshell-{Guid.NewGuid():N}.code");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], EnvironmentName = "Production" });
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.Listen(IPAddress.Loopback, 0);
            server.Limits.MaxRequestBodySize = 8192;
        });
        builder.Services.AddRazorComponents();
        await using var app = builder.Build();
        using var serial = new SemaphoreSlim(1);
        var step = SetupStep.Access;
        var start = false;
        var plan = pending ?? new InstallationPlan("", "development", null, true);
        var paired = false;

        app.Use(async (http, next) =>
        {
            var request = http.Request;
            if (http.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
                request.Host.Host != "127.0.0.1" || request.Host.Port != http.Connection.LocalPort ||
                request.Headers.Origin.Count > 0 && request.Headers.Origin != $"http://{request.Host}")
            {
                http.Response.StatusCode = 403;
                return;
            }
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'";
            http.Response.Headers["Referrer-Policy"] = "same-origin";
            await next();
        });

        IResult Page(string? error = null) => new RazorComponentResult<SetupPage>(new
        {
            Step = step, Plan = plan, Error = error, Session = paired ? session : "",
            Locked = pending is not null, setup.UsesSeparateFiles, setup.HasPreparation
        });

        app.MapGet("/", () =>
        {
            if (!serial.Wait(0)) return Results.StatusCode(409);
            try { return paired ? Results.Text("Setup is in progress. Continue in the original tab or restart --setup.") : Page(); }
            finally { serial.Release(); }
        });
        app.MapPost("/", async (HttpContext http) =>
        {
            if (!http.Request.HasFormContentType || !await serial.WaitAsync(0)) return Results.StatusCode(409);
            try
            {
                var form = await http.Request.ReadFormAsync();
                var action = form["action"].ToString();
                if (!paired)
                {
                    if (action != "unlock" || form["code"].ToString().Trim() != code)
                        return Page("Enter the temporary code from the file shown in the server terminal.");
                    File.Delete(keyFile);
                    paired = true;
                    step = pending is null ? SetupStep.Environment : SetupStep.Administrator;
                    return Page();
                }
                if (form["session"] != session) return Results.StatusCode(403);
                if (step == SetupStep.Environment && action == "review")
                {
                    var tenant = form["tenant"].ToString().Trim();
                    plan = new(form["installation"].ToString().Trim(), form["environment"].ToString().Trim(),
                        tenant.Length == 0 ? null : tenant, form["cli"] == "yes");
                    try { plan.Validate(); }
                    catch (ArgumentException) { return Page("Use 1–100 letters A–Z, digits, dots, underscores or hyphens for each ID."); }
                    step = SetupStep.Administrator;
                    return Page();
                }
                if (step == SetupStep.Administrator && pending is null && action == "edit")
                {
                    step = SetupStep.Environment;
                    return Page();
                }
                if (step == SetupStep.Administrator && action == "install")
                {
                    var password = form["password"].ToString();
                    if (password != form["confirm"].ToString()) return Page("Passwords must match. Enter them again.");
                    try
                    {
                        await setup.InstallAsync(plan, form["email"].ToString().Trim(), password);
                        step = SetupStep.Ready;
                    }
                    catch (ArgumentException) when (setup.PendingPlan is null)
                    {
                        return Page("Check your email and password. Use 12–256 characters with uppercase, lowercase, a number and a symbol.");
                    }
                    catch (Exception)
                    {
                        pending = setup.PendingPlan;
                        return Page("Setup could not finish. Check storage access, preparation scripts and Identity settings on the server. Retry with the same administrator details.");
                    }
                    return Page();
                }
                if (step == SetupStep.Ready && action == "start")
                {
                    start = true;
                    http.Response.OnCompleted(() =>
                    {
                        app.Lifetime.StopApplication();
                        return Task.CompletedTask;
                    });
                    return Results.Text("CloudShell is starting. Open the listening address shown in the server terminal and sign in with your administrator email.");
                }
                return Page("This step has changed. Continue below.");
            }
            finally { serial.Release(); }
        });

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        try
        {
            using (var file = new StreamWriter(new FileStream(keyFile, options))) file.WriteLine(code);
            await app.StartAsync();
            Console.WriteLine($"Open {app.Urls.Single()} to set up CloudShell. This local session expires in 30 minutes.");
            Console.WriteLine($"Read the one-time setup code from {keyFile}");
            await app.WaitForShutdownAsync(timeout.Token);
            return start;
        }
        finally { File.Delete(keyFile); }
    }
}

public enum SetupStep { Access, Environment, Administrator, Ready }

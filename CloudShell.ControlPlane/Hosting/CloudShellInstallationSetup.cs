using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Hosting;
using CloudShell.ControlPlane.Authentication;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Mail;
using System.Security.Claims;
using System.Text.Json;

namespace CloudShell.ControlPlane.Hosting;

public sealed record InstallationPlan(string InstallationId, string EnvironmentId, string? TenantId, bool EnableCliLogin)
{
    public void Validate()
    {
        TenantMembership.RequireId(InstallationId);
        TenantMembership.RequireId(EnvironmentId);
        if (TenantId is not null) TenantMembership.RequireId(TenantId);
    }
}

/// <summary>Host-only setup for a fresh, single-environment installation. Never register this as a management API.</summary>
public sealed partial class CloudShellInstallationSetup
{
    private sealed record Assignment(InstallationPlan Plan, Guid AdministratorId, string? OwnerDigest = null,
        TenantIdentityProvider? Provider = null, TenantIdentityProvider? EnrollmentProvider = null,
        bool OriginalRetired = false);
    private readonly string directory;
    private readonly string root;
    private readonly Dictionary<string, string?> settings;
    private string Pending => Path.Combine(directory, "pending.json");
    private string Ready => Path.Combine(directory, "installation.json");

    public CloudShellInstallationSetup(IHostApplicationBuilder host)
    {
        root = host.Environment.ContentRootPath;
        directory = Path.GetFullPath(host.Configuration["CloudShell:SetupDirectory"] ?? ".cloudshell/installation", root);
        settings = new(host.Configuration.AsEnumerable(), StringComparer.OrdinalIgnoreCase);
        var web = (host.Environment as Microsoft.AspNetCore.Hosting.IWebHostEnvironment)?.WebRootPath ?? Path.Combine(root, "wwwroot");
        var relative = Path.GetRelativePath(web, directory);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Installation settings must be outside the web root.");
        if (new DirectoryInfo(directory).LinkTarget is not null ||
            new FileInfo(Pending).LinkTarget is not null || new FileInfo(Ready).LinkTarget is not null)
            throw new InvalidOperationException("Invalid installation directory.");
    }

    public bool UsesSeparateFiles => settings.ContainsKey("CloudShell:ResourceStorage:FilesRoot");
    public bool HasPreparation => settings.Keys.Any(k => k.StartsWith("CloudShell:Lifecycle:", StringComparison.OrdinalIgnoreCase)
        || k.StartsWith("CloudShell:ResourceStorage:Preparation:", StringComparison.OrdinalIgnoreCase));
    public InstallationPlan? PendingPlan => File.Exists(Pending) ? Read(Pending).Plan : null;

    // Normal startup must not silently fall back to a different environment during an interrupted setup.
    public static void Load(WebApplicationBuilder builder)
    {
        var setup = new CloudShellInstallationSetup(builder);
        if (File.Exists(setup.Ready))
        {
            var assignment = Read(setup.Ready);
            setup.Configure(builder.Configuration, assignment);
            if (assignment.OwnerDigest is not null)
            {
                builder.Services.AddSingleton(new SignupFounder(assignment.AdministratorId.ToString()));
                var additional = builder.Configuration.GetValue<bool>("Authentication:LinkedOpenIdConnect:Enabled")
                    ? setup.GetProvider("Authentication:LinkedOpenIdConnect:") : null;
                var enrollment = setup.Enrollment(builder, assignment, additional);
                if (enrollment is not null) builder.Services.AddSingleton(enrollment);
                var retired = enrollment?.OriginalRetired == true;
                if (assignment.Provider is { } provider)
                {
                    if (!retired && provider != setup.GetProvider())
                        throw new InvalidOperationException("The assigned tenant identity provider has changed.");
                    builder.Services.AddSingleton(provider);
                    builder.Services.AddScoped<CloudShell.Abstractions.Authentication.IExternalOwnerRecovery>(
                        services => services.GetRequiredService<TenantInvitations>());
                    builder.Services.AddSingleton<ExternalOwnerTransfers>();
                    builder.Services.AddScoped<CloudShell.Abstractions.Authentication.IExternalTenantOwnership>(
                        services => services.GetRequiredService<TenantInvitations>());
                    if (!retired) builder.AddTenantProvider(provider, signup: false);
                    builder.Services.AddScoped<CloudShell.Abstractions.Authentication.IExternalTenantMembership>(
                        services => services.GetRequiredService<TenantInvitations>());
                }
                else
                    builder.Services.AddScoped<CloudShell.Abstractions.Authentication.ITenantOwnership>(
                        services => services.GetRequiredService<TenantInvitations>());
                if (additional is not null)
                {
                    if (additional.Authority == assignment.Provider?.Authority)
                        throw new InvalidOperationException("The linked sign-in method requires a distinct issuer.");
                    builder.AddLinkedProvider(additional, configureSession: assignment.Provider is null || retired,
                        enroll: enrollment is not null);
                    builder.Services.AddSingleton(services => new TenantLinkChallenges(additional, assignment.Provider,
                        services.GetRequiredService<TimeProvider>(),
                        !retired && builder.Configuration.GetValue<bool>("Authentication:LinkedOpenIdConnect:AllowMigration")));
                    builder.Services.AddScoped<CloudShell.Abstractions.Authentication.ITenantSignInMethods>(
                        services => services.GetRequiredService<TenantInvitations>());
                }
            }
        }
        else if (File.Exists(setup.Pending)) throw new InvalidOperationException("Resume the pending installation using its original setup method.");
    }

    public FileStream Acquire()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var gate = new FileStream(Path.Combine(directory, "setup.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        try
        {
            if (File.Exists(Ready)) throw new InvalidOperationException("CloudShell has already been installed.");
            EnsureFresh();
            return gate;
        }
        catch { gate.Dispose(); throw; }
    }

    private void EnsureFresh()
    {
        if (settings.Keys.Any(k => k.StartsWith("CloudShell:EnvironmentAccess:", StringComparison.OrdinalIgnoreCase)
            || k.StartsWith("CloudShell:Installation:", StringComparison.OrdinalIgnoreCase)) ||
            settings.ContainsKey("CloudShell:EnvironmentId") ||
            !string.Equals(settings.GetValueOrDefault("Authentication:Mode") ?? "Identity", "Identity", StringComparison.OrdinalIgnoreCase) ||
            settings.ContainsKey("Authentication:CliLogin:ClientId") ||
            !string.Equals(settings.GetValueOrDefault("Persistence:Provider") ?? "Sqlite", "Sqlite", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(settings.GetValueOrDefault("Identity:BuiltIn:Persistence:Provider") ?? "Sqlite", "Sqlite", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Guided setup requires a fresh Identity host with SQLite.");
        var legacyRoot = Path.GetFullPath(settings.GetValueOrDefault(CloudShellDataDirectory.ConfigurationKey) ?? root, root);
        if (File.Exists(Path.Combine(legacyRoot, "Data", "identity.db")) || File.Exists(Path.Combine(legacyRoot, "Data", "cloudshell.db")))
            throw new InvalidOperationException("Existing host data must be migrated separately.");
    }

    private static Assignment Read(string path)
    {
        if (new FileInfo(path).LinkTarget is not null) throw new InvalidDataException();
        var value = JsonSerializer.Deserialize<Assignment>(File.ReadAllBytes(path));
        if (value?.Plan is null || value.AdministratorId == Guid.Empty) throw new InvalidDataException();
        value.Plan.Validate();
        return value;
    }

    private void Configure(ConfigurationManager config, Assignment assignment)
    {
        var plan = assignment.Plan;
        if (assignment.OwnerDigest is not null) ConfigureOwner(config, plan);
        var values = new Dictionary<string, string?>
        {
            ["CloudShell:Installation:Id"] = plan.InstallationId,
            ["CloudShell:EnvironmentId"] = plan.EnvironmentId,
            ["CloudShell:ResourceStorage:Root"] = config["CloudShell:ResourceStorage:Root"] ??
                config[CloudShellDataDirectory.ConfigurationKey] ?? Path.Combine(directory, "data"),
            ["Authentication:Enabled"] = "true",
            ["Authentication:Mode"] = "Identity",
            ["Authentication:AllowLocalSetup"] = "false",
            ["Authentication:BuiltInAuthority:Enabled"] = plan.EnableCliLogin.ToString(),
            ["Authentication:CliLogin:Enabled"] = plan.EnableCliLogin.ToString()
        };
        if (plan.TenantId is { } tenant)
        {
            const string prefix = "CloudShell:EnvironmentAccess:";
            values[prefix + "TenantId"] = tenant;
            values[prefix + "EnvironmentId"] = plan.EnvironmentId;
            // Signup membership comes from Identity. A static grant would bypass version revocation.
            if (assignment.OwnerDigest is null)
            {
                AddMember("setup-cookie", ClaimsIdentity.DefaultIssuer);
                if (plan.EnableCliLogin)
                    AddMember("setup-bearer", config["Authentication:BuiltInAuthority:Issuer"] ?? new BuiltInAuthorityOptions().Issuer);
            }
            else if (config.GetSection(prefix + "Members").Exists())
                throw new InvalidOperationException("Signup installations require local membership.");

            void AddMember(string key, string issuer)
            {
                var member = prefix + "Members:" + key + ":";
                values[member + "Issuer"] = issuer;
                values[member + "Subject"] = assignment.AdministratorId.ToString();
                values[member + "EnvironmentIds:0"] = plan.EnvironmentId;
            }
        }
        else if (config.GetSection("CloudShell:EnvironmentAccess").Exists())
            throw new InvalidOperationException("Cannot change a standalone installation into a tenant assignment.");
        config.AddInMemoryCollection(values);
    }

    public Task InstallAsync(InstallationPlan plan, string email, string password) =>
        InstallAsync(plan, email, password, null);

    private async Task InstallAsync(InstallationPlan plan, string email, string? password, string? ownerDigest, UserLoginInfo? login = null)
    {
        plan.Validate();
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email || email.Length > 256 ||
            login is null && (password is null || password.Length is < 12 or > 256 || !password.Any(char.IsAsciiDigit) || !password.Any(char.IsAsciiLetterLower)
            || !password.Any(char.IsAsciiLetterUpper) || password.All(char.IsAsciiLetterOrDigit)))
            throw new ArgumentException("Supply an email and a strong administrator password.");
        using var gate = Acquire();
        var provider = login is null ? null : SignupProvider;
        var assignment = File.Exists(Pending) ? Read(Pending) : new Assignment(plan, Guid.NewGuid(), ownerDigest, provider);
        if (assignment.Plan != plan || assignment.OwnerDigest != ownerDigest || assignment.Provider != provider) throw new InvalidOperationException("Resume the original installation.");
        if (!File.Exists(Pending))
        {
            var temp = Path.Combine(directory, Path.GetRandomFileName());
            try
            {
                File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(assignment));
                File.Move(temp, Pending);
            }
            finally { File.Delete(temp); }
        }

        // Configure the partition before persistence or lifecycle services can open their first file.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = root, Args = [] });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Logging.ClearProviders();
        Configure(builder.Configuration, assignment);
        builder.AddCloudShellControlPlane();
        await using var app = builder.Build();
        var storage = app.Services.GetRequiredService<IResourceStorage>();
        var files = storage.GetFileDirectory("installation");
        var probe = Path.Combine(files, Path.GetRandomFileName());
        using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        File.Delete(probe);
        app.Services.InitializeCloudShellDatabase(true);
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<IdentityUser>>();
        var auth = services.GetRequiredService<IOptions<CloudShellAuthenticationOptions>>().Value;
        var role = ownerDigest is null ? auth.AdministratorRole : OwnerRole;
        if (!auth.RolePermissions.TryGetValue(role, out var grants) ||
            (ownerDigest is null ? !grants.Contains(CloudShellPermissions.All) : !OwnerPermissions.ToHashSet().SetEquals(grants)) ||
            !auth.RoleResourceGroups.TryGetValue(role, out var groups) || !groups.Contains(CloudShellPermissions.All))
            throw new InvalidOperationException("Administrator role unavailable.");
        var db = services.GetRequiredService<CloudShellIdentityDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (await users.Users.AnyAsync())
        {
            var existing = await users.FindByIdAsync(assignment.AdministratorId.ToString());
            if (existing is null || !await users.IsInRoleAsync(existing, role) ||
                (login is null ? existing.Email != email || !await users.CheckPasswordAsync(existing, password!) :
                    (await users.FindByLoginAsync(login.LoginProvider, login.ProviderKey))?.Id != existing.Id))
                throw new InvalidOperationException("Existing identity store.");
        }
        else
        {
            await services.GetRequiredService<CloudShellIdentitySeeder>().SeedAsync();
            var admin = new IdentityUser(email) { Id = assignment.AdministratorId.ToString(), Email = email, EmailConfirmed = true };
            var created = login is null ? await users.CreateAsync(admin, password!) : await users.CreateAsync(admin);
            if (!created.Succeeded || login is not null && !(await users.AddLoginAsync(admin, login)).Succeeded ||
                !(await users.AddToRoleAsync(admin, role)).Succeeded)
                throw new InvalidOperationException("Administrator creation failed.");
        }
        await transaction.CommitAsync();
        File.Move(Pending, Ready);
    }
}

using CloudShell.ControlPlane.Authentication;
using CloudShell.Abstractions.Authorization;
using Microsoft.Extensions.Configuration;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace CloudShell.ControlPlane.Hosting;

public sealed partial class CloudShellInstallationSetup
{
    private const string Signup = "CloudShell:TenantSignup:";
    internal const string OwnerRole = "CloudShell.TenantOwner";
    private static readonly string[] OwnerPermissions =
    [
        CloudShellPermissions.Administration.ReadMembers, CloudShellPermissions.Administration.InviteMembers,
        CloudShellPermissions.Administration.ManageMembers, CloudShellPermissions.Administration.ReadUsage,
        CloudShellPermissions.Shell.Read, CloudShellPermissions.ResourceGroups.Read,
        CloudShellPermissions.ResourceGroups.Create, CloudShellPermissions.ResourceGroups.Manage,
        CloudShellPermissions.Resources.Read, CloudShellPermissions.Resources.ReadRuntimeManaged,
        CloudShellPermissions.Resources.Create, CloudShellPermissions.Resources.Manage,
        CloudShellPermissions.Observability.Read, CloudShellPermissions.Usage.Read
    ];

    private static void ConfigureOwner(ConfigurationManager config, InstallationPlan plan)
    {
        if (plan.TenantId is null ||
            string.Equals(config["Authentication:AdministratorRole"], OwnerRole, StringComparison.OrdinalIgnoreCase) ||
            config.GetSection($"Authentication:RolePermissions:{OwnerRole}").Exists())
            throw new InvalidOperationException("Tenant ownership requires a dedicated role.");
        var role = new Dictionary<string, string?> { [$"Authentication:RoleResourceGroups:{OwnerRole}:0"] = "*" };
        for (var i = 0; i < OwnerPermissions.Length; i++)
            role[$"Authentication:RolePermissions:{OwnerRole}:{i}"] = OwnerPermissions[i];
        config.AddInMemoryCollection(role);
    }

    private sealed record Challenge(string Email, byte[] Digest, DateTimeOffset Expires);
    private readonly Dictionary<string, Challenge> challenges = new();
    private readonly SemaphoreSlim signupGate = new(1, 1);

    public bool SignupEnabled => bool.TryParse(settings.GetValueOrDefault(Signup + "Enabled"), out var enabled)
        && enabled && !File.Exists(Ready);

    public TenantIdentityProvider? SignupProvider => settings.GetValueOrDefault(Signup + "Provider") switch
    {
        null or "Identity" => null,
        "OpenIdConnect" => GetProvider(),
        _ => throw new InvalidOperationException("Unsupported tenant signup provider.")
    };

    private TenantIdentityProvider GetProvider()
    {
        const string prefix = "Authentication:OpenIdConnect:";
        var provider = new TenantIdentityProvider(settings.GetValueOrDefault(prefix + "Authority") ?? "",
            settings.GetValueOrDefault(prefix + "ClientId") ?? "");
        provider.Validate(!bool.TryParse(settings.GetValueOrDefault(prefix + "RequireHttpsMetadata"), out var https) || https);
        return provider;
    }

    /// <summary>Host boundary. Only supply the validated ID token principal from the pinned OIDC handler.</summary>
    public async Task<bool> CompleteExternalSignupAsync(System.Security.Claims.ClaimsPrincipal principal)
    {
        if (!SignupEnabled || SignupProvider is not { } provider || provider.VerifiedEmail(principal) is not { } email ||
            provider.Login(principal) is not { } login) return false;
        await signupGate.WaitAsync();
        try
        {
            if (!SignupEnabled) return false;
            var plan = PendingPlan ?? SignupPlan();
            var digest = Convert.ToHexString(Hash($"{plan.TenantId}/oidc/{login.ProviderKey}"));
            await InstallAsync(plan, email, null, digest, login);
            return true;
        }
        finally { signupGate.Release(); }
    }

    public void ValidateSignup()
    {
        if (!SignupEnabled) throw new InvalidOperationException("Tenant signup is closed.");
        using var gate = Acquire();
        if (File.Exists(Pending))
        {
            var pending = Read(Pending);
            if (pending.OwnerDigest is null || pending.Provider != SignupProvider)
                throw new InvalidOperationException("Resume the original setup method and provider.");
        }
        SignupPlan().Validate();
    }

    private InstallationPlan SignupPlan() => new(settings.GetValueOrDefault(Signup + "InstallationId") ?? "",
        settings.GetValueOrDefault(Signup + "EnvironmentId") ?? "development",
        Guid.NewGuid().ToString("N"), bool.TryParse(settings.GetValueOrDefault(Signup + "EnableCliLogin"), out var cli) && cli);

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    // The host supplies the delivery channel. Only the opaque challenge handle reaches the browser.
    public async Task<string?> RequestSignupAsync(string email, Func<string, string, Task> deliver)
    {
        if (!SignupEnabled || SignupProvider is not null || email.Length > 256 || !MailAddress.TryCreate(email, out var address) ||
            email != address.Address || email.Any(c => !char.IsAsciiLetterOrDigit(c) && !"@.-_+".Contains(c)))
            return null;
        ValidateSignup();
        var id = Guid.NewGuid().ToString("N");
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        lock (challenges)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var key in challenges.Where(pair => pair.Value.Expires <= now).Select(pair => pair.Key).ToArray())
                challenges.Remove(key);
            if (challenges.Count >= 100 || challenges.Values.Any(c =>
                c.Email.Equals(email, StringComparison.OrdinalIgnoreCase) && c.Expires > now.AddMinutes(9))) return null;
            challenges.Add(id, new(email, Hash(code), now.AddMinutes(10)));
        }
        try { await deliver(email, code); }
        catch
        {
            lock (challenges) challenges.Remove(id);
            throw;
        }
        return id;
    }

    public async Task<bool> CompleteSignupAsync(string id, string code, string password)
    {
        if (!SignupEnabled || SignupProvider is not null) return false;
        await signupGate.WaitAsync();
        try
        {
            Challenge? challenge;
            lock (challenges) challenges.Remove(id, out challenge);
            if (!SignupEnabled || challenge is null || challenge.Expires <= DateTimeOffset.UtcNow ||
                !CryptographicOperations.FixedTimeEquals(challenge.Digest, Hash(code))) return false;
            var plan = PendingPlan ?? SignupPlan();
            var digest = Convert.ToHexString(Hash($"{plan.TenantId}/{challenge.Email}"));
            await InstallAsync(plan, challenge.Email, password, digest);
            return true;
        }
        finally { signupGate.Release(); }
    }
}

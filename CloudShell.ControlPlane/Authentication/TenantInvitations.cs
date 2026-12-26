using CloudShell.Abstractions.Authentication;
using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Hosting;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CloudShell.ControlPlane.Authentication;

// Use the environment's Identity database and a fresh scope per operation.
// Pending users have no credentials, roles or membership. Never adopt an existing account.
internal sealed partial class TenantInvitations(IServiceScopeFactory scopes, IAccountService accounts,
    ICloudShellAuthorizationService authorization, IOptions<CloudShellAuthenticationOptions> options, IOptionsMonitor<CloudShellAuthenticationOptions> mappings,
    AccessAudit audit, EnvironmentAdmission? admission = null, CloudShell.Abstractions.Hosting.IResourceStorage? storage = null,
    SignupFounder? founder = null, TenantIdentityProvider? provider = null, ExternalOwnerTransfers? transfers = null,
    TenantLinkChallenges? links = null, TenantEnrollment? enrollment = null)
    : ITenantInvitations, ITenantOwnership, IExternalTenantMembership, IExternalTenantOwnership
{
    private sealed record Ticket(string Digest, TenantAccessLevel Level, DateTimeOffset Expires);
    private string Provider => $"CloudShell.Tenant/{admission!.Identity.TenantId}/{admission.Identity.EnvironmentId}";
    private bool Available => admission is not null && accounts.LocalUserStoreKind == CloudShellLocalUserStoreKind.Persistent;
    private bool Allowed => Available && authorization.IsAuthenticated &&
        authorization.HasPermission(CloudShellPermissions.Administration.ReadMembers) &&
        authorization.HasPermission(CloudShellPermissions.Administration.InviteMembers);

    private string PausePath => Path.Combine(storage!.GetStateDirectory("tenant-administration"), "invitations.paused");

    private bool Paused()
    {
        try { File.GetAttributes(PausePath); return true; }
        catch (FileNotFoundException) { return false; }
    }

    private bool CanSetPolicy => Available && storage is not null && authorization.IsAuthenticated &&
        authorization.HasPermission(CloudShellPermissions.Administration.ManageTenants);

    public bool? InvitationsPaused => (CanSetPolicy || Allowed) && storage is not null ? Paused() : null;

    public async Task<bool> SetInvitationsPausedAsync(bool paused, CancellationToken token = default)
    {
        using var attempt = audit.Begin(authorization, paused ? "pause-invitations" : "resume-invitations", "tenant", token);
        if (!CanSetPolicy) return false;
        await admission!.EnrollmentChanges.WaitAsync(token);
        try
        {
            if (!CanSetPolicy) return false;
            if (paused)
            {
                using var marker = File.Open(PausePath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            }
            else File.Delete(PausePath);
            attempt.Outcome = "applied";
            return true;
        }
        finally { admission.EnrollmentChanges.Release(); }
    }

    private async Task<bool> CommitEnrollmentAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        bool accepting, CancellationToken token)
    {
        if (storage is null) return false;
        await admission!.EnrollmentChanges.WaitAsync(token);
        try
        {
            if (Paused() || (!accepting && !Allowed)) return false;
            await transaction.CommitAsync(token);
            return true;
        }
        finally { admission.EnrollmentChanges.Release(); }
    }

    private void Admit(string id, string marker)
    {
        var authority = options.Value.BuiltInAuthority;
        var parts = marker.Split('|');
        admission!.AdmitLocal(id, authority.Enabled ? authority.Issuer : null,
            parts.Length == 2 ? parts[1] : "", parts[0] == "suspended", parts[0] == OwnerRole);
    }

    internal async Task RestoreAsync()
    {
        if (!Available)
        {
            if (enrollment is not null) throw new InvalidOperationException("Tenant enrollment requires persistent Identity.");
            return;
        }
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
        await ValidateMigrationsAsync(db);
        foreach (var row in await db.UserTokens.AsNoTracking().Where(t => t.LoginProvider == Provider && t.Name == "member")
                     .Select(t => new { t.UserId, t.Value }).ToListAsync())
            Admit(row.UserId, row.Value!);
        if (founder is not null)
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var owner = (await users.GetUsersInRoleAsync(OwnerRole)).Single();
            if (owner.Id == founder.Id && await users.GetAuthenticationTokenAsync(owner, Provider, "member") is null)
                Admit(owner.Id, OwnerRole);
            if (!admission!.IsOwner(owner.Id))
                throw new InvalidOperationException("Tenant ownership could not be restored.");
            if (enrollment is not null)
            {
                if (enrollment.OriginalRetired && await RemainingAsync(db, default) is > 0 and var count)
                    throw new InvalidOperationException($"Cannot retire the original identity provider. {count} tenant account(s) still require migration, including any suspended accounts.");
                enrollment.Commit();
            }
        }
    }

    public async Task<IReadOnlyList<PendingInvitation>> ListAsync(CancellationToken token = default)
    {
        if (!Allowed) return [];
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
        var rows = await (from ticket in db.UserTokens
                          join user in db.Users on ticket.UserId equals user.Id
                          where ticket.LoginProvider == Provider && ticket.Name == "invite"
                          select new { user.Email, ticket.Value }).ToListAsync(token);
        if (!Allowed) return [];
        return rows.Select(row =>
        {
            var ticket = JsonSerializer.Deserialize<Ticket>(row.Value!)!;
            return new PendingInvitation(row.Email!, ticket.Level, ticket.Expires);
        }).OrderBy(row => row.Email).ToArray();
    }

    public async Task<string?> InviteAsync(string email, TenantAccessLevel level, CancellationToken token = default)
    {
        using var attempt = audit.Begin(authorization, "invite-member", "tenant", token);
        if (!Allowed || !Enum.IsDefined(level) || !SafeRole($"CloudShell.{level}") || !MailAddress.TryCreate(email, out var address) ||
            address.Address != email || email.Length > 256) return null;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (await users.FindByEmailAsync(email) is not null) return null;
        var user = new IdentityUser(email) { Email = email };
        if (!(await users.CreateAsync(user)).Succeeded) return null;
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var ticket = new Ticket(Convert.ToHexString(Digest(code)), level, DateTimeOffset.UtcNow.AddDays(2));
        if (!(await users.SetAuthenticationTokenAsync(user, Provider, "invite", JsonSerializer.Serialize(ticket))).Succeeded ||
            !Allowed) return null;
        if (!await CommitEnrollmentAsync(transaction, false, token)) return null;
        attempt.Subject = AccessAudit.Reference(user.Id);
        attempt.Outcome = "invited";
        return code;
    }

    private static byte[] Digest(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));

    public Task<bool> CancelAsync(string email, CancellationToken token = default) =>
        FinishAsync(email, null, null, token);

    public Task<bool> AcceptAsync(string email, string code, string password, CancellationToken token = default) =>
        provider is not null || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 256
            ? Task.FromResult(false) : FinishAsync(email, code.Trim(), password, token);

    public bool UsesLinkedEnrollment => enrollment is not null;
    public string EnrollmentProofScheme => UsesLinkedEnrollment ? TenantOpenIdConnect.LinkedProof : TenantIdentityProvider.Proof;
    public bool OriginalRetired => enrollment?.OriginalRetired == true;
    public string? EnrollmentAuthority => (enrollment?.Destination ?? provider)?.Authority;

    public string? VerifiedEmail(System.Security.Claims.ClaimsPrincipal principal) =>
        (enrollment?.Destination ?? provider)?.VerifiedEmail(principal);

    public Task<bool> AcceptExternalAsync(System.Security.Claims.ClaimsPrincipal principal, string code, CancellationToken token) =>
        VerifiedEmail(principal) is { } email &&
        (UsesLinkedEnrollment ? links?.Login(principal) : provider?.Login(principal)) is { } login &&
        !string.IsNullOrWhiteSpace(code)
            ? FinishAsync(email, code.Trim(), null, token, login) : Task.FromResult(false);

    private async Task<bool> FinishAsync(string email, string? code, string? password, CancellationToken token,
        UserLoginInfo? login = null)
    {
        var cancel = code is null;
        if (!Available || (cancel && !Allowed) || string.IsNullOrWhiteSpace(email) || email.Length > 256) return false;
        using var attempt = audit.Begin(authorization, cancel ? "cancel-invitation" : "accept-invitation", "tenant", token);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null || user.PasswordHash is not null || user.EmailConfirmed ||
            await users.GetAuthenticationTokenAsync(user, Provider, "invite") is not { } value) return false;
        var ticket = JsonSerializer.Deserialize<Ticket>(value)!;
        if (cancel)
        {
            if (!Allowed || !(await users.DeleteAsync(user)).Succeeded) return false;
        }
        else
        {
            if (ticket.Expires <= DateTimeOffset.UtcNow || !Enum.IsDefined(ticket.Level) ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(ticket.Digest), Digest(code!))) return false;
            var role = $"CloudShell.{ticket.Level}";
            if (!SafeRole(role)) return false;
            user.EmailConfirmed = true;
            var linked = login is null ? await users.AddPasswordAsync(user, password!) : await users.AddLoginAsync(user, login);
            if (!linked.Succeeded ||
                (UsesLinkedEnrollment && (login is null || links is null ||
                    !(await users.SetAuthenticationTokenAsync(user, Provider, Migration, links.Binding(login.ProviderKey))).Succeeded)) ||
                !(await users.AddToRoleAsync(user, role)).Succeeded ||
                !(await users.AddClaimAsync(user, new(CloudShellAuthorizationClaimTypes.ResourceGroup, CloudShellPermissions.All))).Succeeded ||
                !(await users.RemoveAuthenticationTokenAsync(user, Provider, "invite")).Succeeded ||
                !(await users.SetAuthenticationTokenAsync(user, Provider, "member", role)).Succeeded) return false;
        }
        if (cancel) await transaction.CommitAsync(token);
        else
        {
            if (!await CommitEnrollmentAsync(transaction, true, token)) return false;
            Admit(user.Id, $"CloudShell.{ticket.Level}");
        }
        attempt.Subject = AccessAudit.Reference(user.Id);
        attempt.Outcome = cancel ? "cancelled" : "accepted";
        return true;
    }

    public async Task<bool> SetAccessAsync(string email, TenantAccessLevel? level, CancellationToken token = default)
    {
        bool CanManage() => Available && authorization.IsAuthenticated &&
            authorization.HasPermission(CloudShellPermissions.Administration.ReadMembers) &&
            authorization.HasPermission(CloudShellPermissions.Administration.ManageMembers);
        using var attempt = audit.Begin(authorization, level is null ? "suspend-member" : "assign-member-role", "tenant", token);
        if (!CanManage() || string.IsNullOrWhiteSpace(email) || (level.HasValue && !Enum.IsDefined(level.Value))) return false;
        var gate = admission!.MembershipChanges;
        await gate.WaitAsync(token);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            var user = await users.FindByEmailAsync(email.Trim());
            if (user is null || admission.ManagedMember(user.Id) is null ||
                await users.GetAuthenticationTokenAsync(user, Provider, "member") is not { } marker) return false;
            var oldRole = marker.Split('|')[0];
            var role = level is null ? "suspended" : $"CloudShell.{level}";
            if (oldRole == role || (level is not null && !SafeRole(role))) return false;
            var roles = await users.GetRolesAsync(user);
            if (oldRole == "suspended" ? roles.Count != 0 :
                oldRole is not ("CloudShell.Reader" or "CloudShell.Contributor") || roles.Count != 1 || roles[0] != oldRole)
                return false;
            if (roles.Count > 0 && !(await users.RemoveFromRoleAsync(user, oldRole)).Succeeded) return false;
            if (level is not null && !(await users.AddToRoleAsync(user, role)).Succeeded) return false;
            var updated = await RotateAsync(users, user, role);
            if (updated is null || !CanManage()) return false;
            await transaction.CommitAsync(token);
            Admit(user.Id, updated);
            attempt.Subject = AccessAudit.Reference(user.Id);
            attempt.Outcome = role;
            return true;
        }
        finally { gate.Release(); }
    }

    private bool SafeRole(string role)
    {
        // Never delegate a customized role that includes administration or access delegation.
        var defaults = new CloudShellAuthenticationOptions().RolePermissions[role];
        bool Safe(CloudShellAuthenticationOptions configuration) =>
            configuration.RolePermissions.TryGetValue(role, out var permissions) &&
            permissions.All(permission => permission == CloudShellPermissions.Usage.Read ||
                defaults.Contains(permission, StringComparer.OrdinalIgnoreCase));
        return Safe(options.Value) && Safe(mappings.CurrentValue);
    }
}

using CloudShell.Abstractions.Authentication;
using CloudShell.Abstractions.Authorization;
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
internal sealed class TenantInvitations(IServiceScopeFactory scopes, IAccountService accounts,
    ICloudShellAuthorizationService authorization, IOptions<CloudShellAuthenticationOptions> options, IOptionsMonitor<CloudShellAuthenticationOptions> mappings,
    AccessAudit audit, EnvironmentAdmission? admission = null) : ITenantInvitations
{
    private sealed record Ticket(string Digest, TenantAccessLevel Level, DateTimeOffset Expires);
    private string Provider => $"CloudShell.Tenant/{admission!.Identity.TenantId}/{admission.Identity.EnvironmentId}";
    private bool Available => admission is not null && accounts.LocalUserStoreKind == CloudShellLocalUserStoreKind.Persistent;
    private bool Allowed => Available && authorization.IsAuthenticated &&
        authorization.HasPermission(CloudShellPermissions.Administration.ReadMembers) &&
        authorization.HasPermission(CloudShellPermissions.Administration.InviteMembers);

    private void Admit(string id)
    {
        var authority = options.Value.BuiltInAuthority;
        admission!.AdmitLocal(id, authority.Enabled ? authority.Issuer : null);
    }

    internal async Task RestoreAsync()
    {
        if (!Available) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CloudShellIdentityDbContext>();
        foreach (var id in await db.UserTokens.AsNoTracking().Where(t => t.LoginProvider == Provider && t.Name == "member")
                     .Select(t => t.UserId).ToListAsync())
            Admit(id);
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
        await transaction.CommitAsync(token);
        attempt.Subject = AccessAudit.Reference(user.Id);
        attempt.Outcome = "invited";
        return code;
    }

    private static byte[] Digest(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));

    public Task<bool> CancelAsync(string email, CancellationToken token = default) =>
        FinishAsync(email, null, null, token);

    public Task<bool> AcceptAsync(string email, string code, string password, CancellationToken token = default) =>
        string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 256
            ? Task.FromResult(false) : FinishAsync(email, code.Trim(), password, token);

    private async Task<bool> FinishAsync(string email, string? code, string? password, CancellationToken token)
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
            if (!(await users.AddPasswordAsync(user, password!)).Succeeded ||
                !(await users.AddToRoleAsync(user, role)).Succeeded ||
                !(await users.AddClaimAsync(user, new(CloudShellAuthorizationClaimTypes.ResourceGroup, CloudShellPermissions.All))).Succeeded ||
                !(await users.RemoveAuthenticationTokenAsync(user, Provider, "invite")).Succeeded ||
                !(await users.SetAuthenticationTokenAsync(user, Provider, "member", role)).Succeeded) return false;
        }
        await transaction.CommitAsync(token);
        if (!cancel) Admit(user.Id);
        attempt.Subject = AccessAudit.Reference(user.Id);
        attempt.Outcome = cancel ? "cancelled" : "accepted";
        return true;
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

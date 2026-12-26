using System.Security.Claims;
using System.Text.Json;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Hosting;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

namespace CloudShell.ControlPlane.Authentication;

// One writer per destination data directory. Publish changes only after the atomic rename.
internal sealed class OperatorAccessStore
{
    internal const string LocalUserClaim = "cloudshell.local-user";
    private readonly string path;
    private readonly object gate = new();
    private Dictionary<string, string> assignments = [];
    internal bool Enabled { get; }
    private event Action<string>? Revoked;

    public OperatorAccessStore(IConfiguration configuration, IWebHostEnvironment host,
        ResourceEnvironmentScope scope, EnvironmentAdmission? admission = null)
    {
        var destination = AccessAudit.Reference(scope.InstanceId, admission?.Identity.TenantId,
            admission?.Identity.EnvironmentId ?? scope.EnvironmentId);
        path = CloudShellDataDirectory.ResolvePath($"Data/operator-access-{destination}.json", configuration, host);
        var relative = Path.GetRelativePath(host.WebRootPath ?? Path.Combine(host.ContentRootPath, "wwwroot"), path);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return;
        Enabled = true;
        assignments = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(path)) ?? throw new InvalidDataException()
            : [];
    }

    internal static string? Subject(ClaimsPrincipal principal)
    {
        if (principal.Identities.ToArray() is not [{ IsAuthenticated: true } identity]) return null;
        var subjects = identity.Claims.Where(c => c.Type is "sub" or ClaimTypes.NameIdentifier)
            .Select(c => (c.Issuer, c.Value)).Distinct().ToArray();
        if (subjects is not [var subject] || string.IsNullOrWhiteSpace(subject.Value)) return null;
        // Only password tokens issued for a local user share the Identity cookie namespace.
        var local = identity.AuthenticationType == IdentityConstants.ApplicationScheme ||
            identity.AuthenticationType == "CloudShell.BuiltInBearer" && identity.HasClaim(LocalUserClaim, "true");
        return local ? AccessAudit.Reference("identity", subject.Value)
            : AccessAudit.Reference("external", subject.Issuer, subject.Value);
    }

    internal string? Lookup(string key)
    {
        lock (gate) return assignments.GetValueOrDefault(key);
    }

    internal bool Set(string subject, OperatorKey key, bool grant)
    {
        lock (gate)
        {
            if (!Enabled) throw new InvalidOperationException("Operator assignments require private storage.");
            if ((assignments.GetValueOrDefault(key.Id) == key.Scope) == grant) return false;
            var next = new Dictionary<string, string>(assignments);
            if (grant) next[key.Id] = key.Scope;
            else next.Remove(key.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var stream = new FileStream(temp, options)) JsonSerializer.Serialize(stream, next);
                File.Move(temp, path, overwrite: true);
                assignments = next;
            }
            finally { File.Delete(temp); }
        }
        if (!grant) Revoked?.Invoke(subject);
        return true;
    }

    internal IDisposable Watch(string subject, Action revoke)
    {
        void Changed(string id) { if (id == subject) revoke(); }
        Revoked += Changed;
        return new Subscription(() => Revoked -= Changed);
    }

    internal sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

// Read the authoritative assignment even when the caller cannot browse the group.
internal sealed record OperatorKey(string Id, string Scope);

internal sealed class OperatorAccess(OperatorAccessStore store, EfCoreResourceStore registrations,
    ResourceDeclarationStore declarations)
{
    internal bool Enabled => store.Enabled;

    internal OperatorKey? Key(string subject, string resource, string? group, bool requireExactGroup = true)
    {
        var persisted = registrations.GetRegistration(resource);
        var declaration = persisted is null ? declarations.GetDeclaration(resource) : null;
        var provider = persisted?.ProviderId ?? declaration?.ProviderId;
        var assigned = persisted is null ? declaration?.ResourceGroupId : persisted.ResourceGroupId;
        if (provider is null || (requireExactGroup || group is not null) && !string.Equals(group, assigned, StringComparison.OrdinalIgnoreCase))
            return null;
        return new(AccessAudit.Reference(subject, resource), AccessAudit.Reference(provider, assigned));
    }

    internal bool Allows(string subject, string resource, string? group) =>
        store.Lookup(AccessAudit.Reference(subject, resource)) is { } scope &&
        Key(subject, resource, group, requireExactGroup: false)?.Scope == scope;

    internal bool Set(string subject, OperatorKey key, bool grant) => store.Set(subject, key, grant);
    internal IDisposable Watch(string subject, Action revoke) => store.Watch(subject, revoke);
}

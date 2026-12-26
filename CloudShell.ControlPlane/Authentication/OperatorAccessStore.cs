using System.Security.Claims;
using System.Text.Json;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Hosting;
using CloudShell.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;

namespace CloudShell.ControlPlane.Authentication;

internal sealed record StoredOperatorAssignment(Guid Id, string Scope, string? Subject = null,
    string? ResourceId = null, string? GroupId = null, bool Local = false);

// One writer per destination data directory. Publish changes only after the atomic rename.
internal sealed class OperatorAccessStore
{
    internal const string LocalUserClaim = "cloudshell.local-user";
    private readonly string path;
    private readonly object gate = new();
    private Dictionary<string, StoredOperatorAssignment> assignments = [];
    internal bool Enabled { get; }
    private event Action<string?>? Revoked;
    private event Action<string>? MemberRemoved;
    private HashSet<string> groupSubjects = [];

    private void IndexGroups() => groupSubjects = assignments.Values.Select(entry => entry.Scope)
        .Where(value => value.StartsWith("group:", StringComparison.Ordinal)).ToHashSet();

    internal bool HasGroupGrant(string subject)
    {
        lock (gate) return groupSubjects.Contains("group:" + subject);
    }

    internal void InvalidateGroup(string group) => MemberRemoved?.Invoke(group);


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
        if (!File.Exists(path)) return;
        var entries = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllBytes(path))
            ?? throw new InvalidDataException();
        foreach (var (key, value) in entries)
            assignments[key] = value.ValueKind == JsonValueKind.String
                ? new(Guid.NewGuid(), value.GetString()!)
                : value.Deserialize<StoredOperatorAssignment>() ?? throw new InvalidDataException();
        IndexGroups();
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
        lock (gate) return assignments.GetValueOrDefault(key)?.Scope;
    }

    internal KeyValuePair<string, StoredOperatorAssignment>[] Snapshot()
    {
        lock (gate) return assignments.ToArray();
    }

    internal bool Set(string subject, OperatorKey key, bool grant, string? resource, string? group, bool local)
    {
        lock (gate)
        {
            if (!Enabled) throw new InvalidOperationException("Operator assignments require private storage.");
            var current = assignments.GetValueOrDefault(key.Id);
            var matches = current?.Scope == key.Scope;
            // An exact repeat grant can supply the missing metadata for an older entry.
            if (matches == grant && (!grant || current?.Subject is not null)) return false;
            var next = new Dictionary<string, StoredOperatorAssignment>(assignments);
            if (grant) next[key.Id] = new(Guid.NewGuid(), key.Scope, subject, resource, group, local);
            else next.Remove(key.Id);
            Save(next);
            if (grant) return !matches;
        }
        Revoked?.Invoke(subject);
        return true;
    }

    internal bool Remove(string key, StoredOperatorAssignment expected)
    {
        lock (gate)
        {
            if (!Enabled || assignments.GetValueOrDefault(key) != expected) return false;
            var next = new Dictionary<string, StoredOperatorAssignment>(assignments);
            next.Remove(key);
            Save(next);
        }
        Revoked?.Invoke(expected.Subject);
        return true;
    }

    private void Save(Dictionary<string, StoredOperatorAssignment> next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, options)) JsonSerializer.Serialize(stream, next);
            File.Move(temp, path, overwrite: true);
            assignments = next;
            IndexGroups();
        }
        finally { File.Delete(temp); }
    }

    internal IDisposable Watch(string subject, Action revoke)
    {
        void Changed(string? id) { if (id is null || id == subject) revoke(); }
        void Moved(string group)
        {
            var key = OperatorKey.ForGroup(subject, group);
            if (Lookup(key.Id) == key.Scope) revoke();
        }
        Revoked += Changed;
        MemberRemoved += Moved;
        return new Subscription(() =>
        {
            Revoked -= Changed;
            MemberRemoved -= Moved;
        });
    }

    internal sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}

internal sealed record OperatorKey(string Id, string Scope)
{
    internal static OperatorKey ForGroup(string subject, string group) =>
        new(AccessAudit.Reference("group", subject, group.ToUpperInvariant()), "group:" + subject);
}

internal sealed class OperatorAccess(OperatorAccessStore store, EfCoreResourceStore registrations,
    ResourceDeclarationStore declarations)
{
    internal bool Enabled => store.Enabled;

    // Resolve membership even when the operator cannot browse the group.
    private (string? Provider, string? Group) Registration(string resource)
    {
        var persisted = registrations.GetRegistration(resource);
        var declaration = persisted is null ? declarations.GetDeclaration(resource) : null;
        var provider = persisted?.ProviderId ?? declaration?.ProviderId;
        var assigned = persisted is null ? declaration?.ResourceGroupId : persisted.ResourceGroupId;
        return (provider, assigned);
    }

    internal OperatorKey? Key(string subject, string resource, string? group)
    {
        var (provider, assigned) = Registration(resource);
        if (provider is null || !string.Equals(group, assigned, StringComparison.OrdinalIgnoreCase)) return null;
        return new(AccessAudit.Reference(subject, resource), AccessAudit.Reference(provider, assigned));
    }

    internal bool Allows(string subject, string resource, string? group, List<ResourceGrantSource>? sources)
    {
        var scope = store.Lookup(AccessAudit.Reference(subject, resource));
        if (scope is null && !store.HasGroupGrant(subject)) return false;
        var (provider, assigned) = Registration(resource);
        if (provider is null || group is not null && !string.Equals(group, assigned, StringComparison.OrdinalIgnoreCase))
            return false;

        var direct = scope is not null && scope == AccessAudit.Reference(provider, assigned);
        if (direct) sources?.Add(new(ResourceGrantSourceKind.OperatorAssignment));
        if (assigned is null) return direct;
        var key = OperatorKey.ForGroup(subject, assigned);
        var inherited = store.Lookup(key.Id) == key.Scope;
        if (inherited) sources?.Add(new(ResourceGrantSourceKind.GroupOperatorAssignment));
        return direct || inherited;
    }

    internal void InvalidateGroup(string group) => store.InvalidateGroup(group);

    internal bool Set(string subject, OperatorKey key, bool grant, string? resource, string? group, bool local) =>
        store.Set(subject, key, grant, resource, group, local);

    internal KeyValuePair<string, StoredOperatorAssignment>[] Snapshot() => store.Snapshot();
    internal bool Remove(string key, StoredOperatorAssignment expected) => store.Remove(key, expected);

    // Review uses the unfiltered destination inventory. Share lookups only within one request.
    internal Func<StoredOperatorAssignment, OperatorAssignmentIssue?> CaptureTargetCheck()
    {
        var groups = new Lazy<HashSet<string>>(() => registrations.GetResourceGroups().Select(g => g.Id)
            .Concat(declarations.GetResourceGroups().Select(g => g.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var resources = new Dictionary<string, (string? Provider, string? Group)>();
        return Check;

        OperatorAssignmentIssue? Check(StoredOperatorAssignment entry)
        {
            if (entry.Subject is null) return OperatorAssignmentIssue.LegacyUnverified;
            if (entry.ResourceId is { } resource)
            {
                if (!resources.TryGetValue(resource, out var registration))
                    resources[resource] = registration = Registration(resource);
                var (provider, group) = registration;
                if (provider is null) return OperatorAssignmentIssue.ResourceMissing;
                if (AccessAudit.Reference(provider, group) != entry.Scope) return OperatorAssignmentIssue.RegistrationChanged;
            }
            return entry.GroupId is { } id && !groups.Value.Contains(id) ? OperatorAssignmentIssue.GroupMissing : null;
        }
    }

    internal IDisposable Watch(string subject, Action revoke) => store.Watch(subject, revoke);
}

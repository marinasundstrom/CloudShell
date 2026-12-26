using System.Security.Claims;

namespace CloudShell.Abstractions.Authorization;

/// <summary>Administrator-configured membership of one tenant. Environment grants are explicit.</summary>
public sealed class TenantMembershipOptions
{
    public string TenantId { get; set; } = "";
    public List<TenantMember> Members { get; set; } = [];
}

public sealed class TenantMember
{
    public string Issuer { get; set; } = "";
    public string Subject { get; set; } = "";
    public List<string> EnvironmentIds { get; set; } = [];
}

/// <summary>Immutable policy for a single installation. Authentication must validate the issuer.</summary>
public sealed class TenantMembership
{
    private readonly Dictionary<(string Issuer, string Subject), HashSet<string>> grants = [];

    public TenantMembership(TenantMembershipOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        TenantId = RequireId(options.TenantId);
        foreach (var member in options.Members)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(member.Issuer);
            ArgumentException.ThrowIfNullOrWhiteSpace(member.Subject);
            var environments = member.EnvironmentIds.Select(RequireId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!grants.TryAdd((member.Issuer, member.Subject), environments))
                throw new ArgumentException("Duplicate tenant member.", nameof(options));
        }
    }

    public string TenantId { get; }

    public IEnumerable<(string Issuer, string Subject)> MembersOf(string environmentId) =>
        grants.Where(entry => entry.Value.Contains(environmentId)).Select(entry => entry.Key);

    public bool CanEnter(ClaimsPrincipal caller, string environmentId)
    {
        // Never combine the subject of one identity with grants from another.
        if (caller.Identities.ToArray() is not [{ IsAuthenticated: true } identity])
            return false;

        var subjects = identity.Claims
            .Where(c => c.Type is "sub" or ClaimTypes.NameIdentifier)
            .Select(c => (c.Issuer, c.Value))
            .Distinct().ToArray();
        return subjects is [var subject] && grants.TryGetValue(subject, out var allowed)
            && allowed.Contains(environmentId);
    }

    public static string RequireId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 100 ||
            !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new ArgumentException("Expected a tenant or environment identifier of 1–100 ASCII letters, digits, dots, underscores or hyphens.");
        return id;
    }
}

using CloudShell.Abstractions.Authorization;
using System.Security.Claims;

namespace CloudShell.Abstractions.Tests;

public sealed class TenantMembershipTests
{
    private static ClaimsIdentity Identity(string subject = "alice", string issuer = "directory") =>
        new([new Claim("sub", subject, ClaimValueTypes.String, issuer)], "external");

    [Fact]
    public void AdmissionRequiresOneAuthenticatedSubjectAndAnExplicitEnvironment()
    {
        var member = new TenantMember { Issuer = "directory", Subject = "alice", EnvironmentIds = ["test"] };
        var policy = new TenantMembership(new() { TenantId = "acme", Members = [member] });
        member.EnvironmentIds.Add("production");
        Assert.True(policy.CanEnter(new(Identity()), "TEST"));
        Assert.False(policy.CanEnter(new(Identity()), "production"));
        Assert.False(policy.CanEnter(new(Identity("Alice")), "test"));
        Assert.False(policy.CanEnter(new(Identity(issuer: "Directory")), "test"));
        Assert.False(policy.CanEnter(new(new ClaimsIdentity(Identity().Claims)), "test"));
        Assert.False(policy.CanEnter(new(new[] { Identity(), Identity("bob") }), "test"));
        var ambiguous = Identity();
        ambiguous.AddClaim(new Claim(ClaimTypes.NameIdentifier, "bob"));
        Assert.False(policy.CanEnter(new(ambiguous), "test"));
        Assert.False(policy.CanEnter(new(new ClaimsIdentity(
            [new Claim(ClaimTypes.Email, "alice", ClaimValueTypes.String, "directory")], "external")), "test"));
    }

    [Fact]
    public void DuplicateMembersAndWildcardGrantsAreRejected()
    {
        var member = new TenantMember { Issuer = "directory", Subject = "alice" };
        Assert.Throws<ArgumentException>(() => new TenantMembership(new() { TenantId = "acme", Members = [member, member] }));
        member.EnvironmentIds.Add("*");
        Assert.Throws<ArgumentException>(() => new TenantMembership(new() { TenantId = "acme", Members = [member] }));
    }
}

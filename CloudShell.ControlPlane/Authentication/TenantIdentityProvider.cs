using Microsoft.AspNetCore.Identity;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;

namespace CloudShell.ControlPlane.Authentication;

/// <summary>Immutable trust boundary of a signup installation. No credentials are persisted here.</summary>
public sealed record TenantIdentityProvider(string Authority, string ClientId)
{
    internal const string Scheme = "CloudShell.TenantOidc";
    internal const string Proof = CloudShell.Abstractions.Authentication.IExternalTenantMembership.ProofScheme;

    internal void Validate(bool requireHttps)
    {
        if (!Uri.TryCreate(Authority, UriKind.Absolute, out var uri) || uri.UserInfo != "" ||
            uri.Query != "" || uri.Fragment != "" || string.IsNullOrWhiteSpace(ClientId) ||
            uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback && !requireHttps))
            throw new InvalidOperationException("Tenant authentication requires a trusted OpenID Connect issuer and client.");
    }

    // Only call after the OIDC handler verifies the signature, audience, issuer, state and nonce.
    internal UserLoginInfo? Login(ClaimsPrincipal principal)
    {
        if (principal.Identities.ToArray() is not [{ IsAuthenticated: true } identity] ||
            identity.FindAll("sub").ToArray() is not [var subject] || subject.Issuer != Authority ||
            string.IsNullOrWhiteSpace(subject.Value) || subject.Value.Length > 255) return null;
        var key = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new[] { Authority, subject.Value }));
        return new(Scheme, Convert.ToHexString(key), "OpenID Connect");
    }

    public string? VerifiedEmail(ClaimsPrincipal principal)
    {
        if (Login(principal) is null || principal.FindAll("email_verified").ToArray() is not [var verified] ||
            verified.Issuer != Authority || !string.Equals(verified.Value, "true", StringComparison.OrdinalIgnoreCase) ||
            principal.FindAll("email").ToArray() is not [var email] || email.Issuer != Authority ||
            email.Value.Length > 256 || !MailAddress.TryCreate(email.Value, out var address) || address.Address != email.Value ||
            email.Value.Any(c => !char.IsAsciiLetterOrDigit(c) && !"@.-_+".Contains(c))) return null;
        return email.Value;
    }
}

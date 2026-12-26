using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace CloudShell.ControlPlane.Authentication;

/// <summary>Private destination-side evidence. References are SHA-256 fingerprints.</summary>
public sealed record AccessAuditEntry(
    Guid EventId, DateTimeOffset Timestamp, string? TraceId,
    string InstanceId, string? TenantId, string EnvironmentId,
    string Actor, string Operation, string ResourceReference, string? SubjectReference,
    string Outcome, string? PermissionReference = null);

/// <summary>Register a thread-safe singleton to replace the host's local audit file.</summary>
public interface IAccessAuditSink
{
    void Append(AccessAuditEntry entry);
}

internal sealed class FileAccessAuditSink(IWebHostEnvironment host) : IAccessAuditSink
{
    private readonly object gate = new();

    public void Append(AccessAuditEntry entry)
    {
        var directory = Path.Combine(host.ContentRootPath, "Data");
        var path = Path.Combine(directory, "access-audit.jsonl");
        if (!string.IsNullOrEmpty(host.WebRootPath) &&
            Path.GetRelativePath(host.WebRootPath, path).Split(Path.DirectorySeparatorChar)[0] != "..")
            throw new InvalidOperationException("The audit file must be outside the web root.");

        var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        lock (gate)
        {
            Directory.CreateDirectory(directory);
            using var stream = new FileStream(path, options);
            JsonSerializer.Serialize(stream, entry);
            stream.WriteByte((byte)'\n');
        }
    }
}

public sealed class AccessAudit(IAccessAuditSink sink, ResourceEnvironmentScope scope,
    ILogger<AccessAudit> logger, EnvironmentAdmission? admission = null)
{
    internal static string Reference(params string?[] parts) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));

    internal static string Identity(ClaimsPrincipal user)
    {
        if (user.Identity is not ClaimsIdentity { IsAuthenticated: true } identity) return "anonymous";
        var id = identity.FindFirst("sub") ?? identity.FindFirst(ClaimTypes.NameIdentifier)
            ?? identity.FindFirst("client_id") ?? identity.FindFirst(identity.NameClaimType);
        return id is null ? "unidentified" : Reference(id.Issuer, id.Value);
    }

    internal Attempt Begin(ICloudShellAuthorizationService authorization, string operation,
        string resourceId, CancellationToken cancellationToken) =>
        new(this, new(Guid.NewGuid(), DateTimeOffset.UtcNow, Activity.Current?.TraceId.ToString(),
            scope.InstanceId, admission?.Identity.TenantId, admission?.Identity.EnvironmentId ?? scope.EnvironmentId,
            authorization is ClaimsCloudShellAuthorizationService claims ? claims.AuditActor : "custom",
            operation, Reference(resourceId), null, "failed"), cancellationToken);

    internal sealed class Attempt(AccessAudit audit, AccessAuditEntry entry, CancellationToken token) : IDisposable
    {
        public string Outcome { get; set; } = "failed";
        public string? Permission { get; set; }
        public string? Subject { get; set; }

        public void Dispose() => audit.Write(entry with
        {
            Outcome = Outcome == "failed" && token.IsCancellationRequested ? "cancelled" : Outcome,
            SubjectReference = Subject,
            PermissionReference = Permission
        });
    }

    private void Write(AccessAuditEntry entry)
    {
        try { sink.Append(entry); }
        catch (Exception)
        {
            // Sink errors may contain private data. Preserve the domain result.
            logger.LogError("Could not write access audit event {EventId}", entry.EventId);
        }
    }
}

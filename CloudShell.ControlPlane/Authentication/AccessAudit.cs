using System.Diagnostics;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CloudShell.ControlPlane.Authentication;

/// <summary>Private destination-side evidence. References are SHA-256 fingerprints.</summary>
public sealed record AccessAuditEntry(
    Guid EventId, DateTimeOffset Timestamp, string? TraceId,
    string InstanceId, string? TenantId, string EnvironmentId,
    string Actor, string Operation, string? ResourceReference, string? SubjectReference,
    string Outcome, string? PermissionReference = null, string? GroupReference = null);

/// <summary>Register a thread-safe singleton to replace the host's local audit file.</summary>
public interface IAccessAuditSink
{
    void Append(AccessAuditEntry entry);
}

internal sealed class FileAccessAuditSink(IWebHostEnvironment host, IConfiguration configuration) : IAccessAuditSink
{
    private readonly string directory = CloudShellDataDirectory.ResolvePath("Data", configuration, host);
    private readonly object gate = new();

    public void Append(AccessAuditEntry entry)
    {
        var path = Path.Combine(directory, "access-audit.jsonl");
        var webRoot = host.WebRootPath ?? Path.Combine(host.ContentRootPath, "wwwroot");
        var relative = Path.GetRelativePath(webRoot, path);
        if (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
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
        return string.IsNullOrWhiteSpace(id?.Value) ? "unidentified" : Reference(id.Issuer, id.Value);
    }

    internal void RecordMapping(string role, string value, bool group, bool added) =>
        Write(new(Guid.NewGuid(), DateTimeOffset.UtcNow, null, scope.InstanceId, admission?.Identity.TenantId,
            admission?.Identity.EnvironmentId ?? scope.EnvironmentId, "configuration",
            added ? "add-role-mapping" : "remove-role-mapping", null, Reference(role), "applied",
            group ? null : Reference(value), group ? Reference(value) : null));

    internal Attempt Begin(ICloudShellAuthorizationService authorization, string operation,
        string resourceId, CancellationToken cancellationToken, bool group = false) =>
        new(this, new(Guid.NewGuid(), DateTimeOffset.UtcNow, Activity.Current?.TraceId.ToString(),
            scope.InstanceId, admission?.Identity.TenantId, admission?.Identity.EnvironmentId ?? scope.EnvironmentId,
            authorization is ClaimsCloudShellAuthorizationService claims ? claims.AuditActor : "custom",
            operation, group ? null : Reference(resourceId), null, "failed",
            GroupReference: group ? Reference(resourceId) : null), cancellationToken);

    internal sealed class Attempt(AccessAudit audit, AccessAuditEntry entry, CancellationToken token) : IDisposable
    {
        internal Guid EventId => entry.EventId;
        internal string Actor => entry.Actor;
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

using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CloudShell.ControlPlane.Hosting;

internal sealed class ResourceStorage : IResourceStorage
{
    private readonly string state;
    private readonly string files;
    private readonly string partition;

    internal ResourceStorage(IConfiguration config, IHostEnvironment host)
    {
        var access = config.GetSection("CloudShell:EnvironmentAccess");
        var environment = access.Exists() ? TenantMembership.RequireId(access["EnvironmentId"] ?? "")
            : config["CloudShell:EnvironmentId"] ?? host.EnvironmentName;
        ArgumentException.ThrowIfNullOrWhiteSpace(environment);
        var tenant = access.Exists() ? TenantMembership.RequireId(access["TenantId"] ?? "") : null;
        partition = (tenant is null ? "environments" : "tenant-" + Key(tenant)) +
            "/env-" + Key(environment.ToUpperInvariant());
        var root = config["CloudShell:ResourceStorage:Root"] ?? config[CloudShellDataDirectory.ConfigurationKey]
            ?? host.ContentRootPath;
        state = Resolve(root);
        files = config["CloudShell:ResourceStorage:FilesRoot"] is { } mounted ? Resolve(mounted) : state;

        string Resolve(string value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            var path = Path.GetFullPath(value, host.ContentRootPath);
            var web = (host as IWebHostEnvironment)?.WebRootPath ?? Path.Combine(host.ContentRootPath, "wwwroot");
            if (Within(web, path) || Within(web, Path.Combine(path, partition))) throw new InvalidOperationException("Storage must be outside the web root.");
            return path;
        }
    }

    private static string Key(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static bool Within(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    public string GetStateDirectory(string purpose, string? resourceId = null) =>
        Allocate(state, "state", purpose, resourceId);

    public string GetFileDirectory(string purpose, string? resourceId = null) =>
        Allocate(files, "files", purpose, resourceId);

    public string? FindFileDirectory(string purpose, string? resourceId = null)
    {
        var path = Allocate(files, "files", purpose, resourceId, create: false);
        return Directory.Exists(path) ? path : null;
    }

    internal string UserDirectory(string purpose, string issuer, string subject) =>
        Allocate(files, "users", purpose, JsonSerializer.Serialize(new[] { issuer, subject }));

    private string Allocate(string root, string area, string purpose, string? id, bool create = true)
    {
        if (string.IsNullOrEmpty(purpose) || purpose.Length > 80 ||
            !purpose.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
            throw new ArgumentException("Expected a lowercase storage purpose.", nameof(purpose));
        if (id is not null) ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var suffix = id is null ? "shared" : Key(id);
        return ResolveUnder(root, $"{partition}/{area}/{purpose}/{suffix}", directory: true, create);
    }

    internal string ControlPlanePath(string relative) =>
        ResolveUnder(GetStateDirectory("control-plane"), relative, directory: false);

    private static string ResolveUnder(string root, string relative, bool directory, bool create = true)
    {
        if (Path.IsPathRooted(relative) || relative.Contains('\\') && !OperatingSystem.IsWindows() ||
            relative.Contains(':') || relative.Split('/', '\\').Any(segment => segment is ".." or "."))
            throw new InvalidOperationException("Storage paths must stay inside the assigned directory.");
        var target = Path.GetFullPath(relative, root);
        if (!Within(root, target)) throw new InvalidOperationException("Invalid storage location.");

        // The administrator controls the root and ancestors. Refuse existing redirects beneath it.
        var current = root;
        foreach (var segment in Path.GetRelativePath(root, target).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if (new FileInfo(current).LinkTarget is not null || new DirectoryInfo(current).LinkTarget is not null)
                throw new InvalidOperationException("Storage cannot follow a link outside its allocation.");
            if (!directory && current == target) break;
            if (!create) continue;
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(current);
            else Directory.CreateDirectory(current, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        return target;
    }
}

internal sealed class UserStorage(ResourceStorage storage, IHttpContextAccessor accessor,
    ICloudShellAuthorizationService authorization) : IUserStorage
{
    public string GetDirectory(string purpose)
    {
        if (!authorization.IsAuthenticated || accessor.HttpContext?.User.Identities.ToArray()
            is not [{ IsAuthenticated: true } identity]) throw new UnauthorizedAccessException();
        var subjects = identity.Claims.Where(c => c.Type is "sub" or ClaimTypes.NameIdentifier)
            .Select(c => (c.Issuer, c.Value)).Distinct().ToArray();
        if (subjects is not [var subject] || string.IsNullOrWhiteSpace(subject.Value))
            throw new UnauthorizedAccessException();
        return storage.UserDirectory(purpose, subject.Issuer, subject.Value);
    }
}

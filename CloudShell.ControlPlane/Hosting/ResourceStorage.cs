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
    private readonly string? filesRootId;
    private readonly string partition;

    internal AssignmentLifecycle? Lifecycle { get; }

    internal ResourceStorage(IConfiguration config, IHostEnvironment host, bool recovery = false)
    {
        (state, files, filesRootId, partition, Lifecycle) = Prepare(config, host,
            recovery ? AssignmentOperation.Recovery : AssignmentOperation.Startup);
        if (!recovery) VerifyFilesRoot();
    }

    internal static (string State, string Files, string? FilesRootId, string Partition, AssignmentLifecycle? Lifecycle) Prepare(
        IConfiguration config, IHostEnvironment host, AssignmentOperation operation)
    {
        var access = config.GetSection("CloudShell:EnvironmentAccess");
        var tenant = access.Exists() ? TenantMembership.RequireId(access["TenantId"] ?? "") : null;
        if (operation == AssignmentOperation.CreateTenant && tenant is null)
            throw new InvalidOperationException("Tenant creation requires a configured tenant ID.");
        var environment = operation == AssignmentOperation.CreateTenant ? null
            : access.Exists() ? TenantMembership.RequireId(access["EnvironmentId"] ?? "")
            : config["CloudShell:EnvironmentId"] ?? (operation is AssignmentOperation.Startup or AssignmentOperation.Recovery
                ? host.EnvironmentName : throw new InvalidOperationException("Environment creation requires an explicit ID."));
        var partition = tenant is null ? "environments" : "tenant-" + Key(tenant);
        if (environment is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(environment);
            partition += "/env-" + Key(environment.ToUpperInvariant());
        }
        var root = config["CloudShell:ResourceStorage:Root"] ?? config[CloudShellDataDirectory.ConfigurationKey]
            ?? host.ContentRootPath;
        string? filesRootId = null;
        var state = Resolve(root);
        var files = config["CloudShell:ResourceStorage:FilesRoot"] is { } mounted ? Resolve(mounted) : state;
        if (config["CloudShell:ResourceStorage:FilesRootId"] is { } id)
        {
            if (config["CloudShell:ResourceStorage:FilesRoot"] is null)
                throw new InvalidOperationException("FilesRootId requires an explicit FilesRoot.");
            filesRootId = TenantMembership.RequireId(id);
        }
        CheckRoot(state);
        CheckRoot(files);
        var lifecycle = ResourceStoragePreparation.Run(config, tenant, environment, state, files, partition, operation,
            () => LifecycleDatabase(state, partition));
        CheckRoot(state);
        CheckRoot(files);
        return (state, files, filesRootId, partition, lifecycle);

        string Resolve(string value)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            var path = Path.GetFullPath(value, host.ContentRootPath);
            var web = (host as IWebHostEnvironment)?.WebRootPath ?? Path.Combine(host.ContentRootPath, "wwwroot");
            if (Within(web, path) || Within(web, Path.Combine(path, partition))) throw new InvalidOperationException("Storage must be outside the web root.");
            return path;
        }
    }

    private static string LifecycleDatabase(string state, string partition)
    {
        CheckRoot(state);
        var owner = partition.StartsWith("tenant-", StringComparison.Ordinal) ? partition.Split('/')[0] : partition;
        var directory = ResolveUnder(state, owner + "/lifecycle", directory: true);
        const string name = "assignments.db";
        foreach (var file in new[] { name, name + ".lock" })
            foreach (var suffix in new[] { "", "-journal", "-wal", "-shm" })
                ResolveUnder(directory, file + suffix, directory: false, create: false);
        return Path.Combine(directory, name);
    }

    private static void CheckRoot(string path)
    {
        if (new DirectoryInfo(path).LinkTarget is not null ||
            Directory.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("Storage cannot follow a redirected directory.");
    }

    private void VerifyFilesRoot()
    {
        if (filesRootId is null) return;
        var marker = new FileInfo(Path.Combine(files, ".cloudshell-root-id"));
        if (!marker.Exists || marker.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            marker.Length > 128 || File.ReadAllText(marker.FullName).TrimEnd('\r', '\n') != filesRootId)
            throw new IOException("The assigned files root is missing or has the wrong identity.");
    }

    internal void ValidateStateFiles(string purpose, params ReadOnlySpan<string> names)
    {
        var directory = Allocate(state, "state", purpose, null, create: false);
        if (!Directory.Exists(directory)) throw new IOException("Missing state directory.");
        foreach (var name in names)
            ResolveUnder(directory, name, directory: false, create: false);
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

    public string? FindStateDirectory(string purpose, string? resourceId = null)
    {
        var path = Allocate(state, "state", purpose, resourceId, create: false);
        return Directory.Exists(path) ? path : null;
    }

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
        CheckRoot(root);
        if (area != "state") VerifyFilesRoot();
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

        // The administrator controls the root and its ancestors. The environment
        // directory is the private boundary, even when its parent is shared.
        var depth = 0;
        var current = root;
        foreach (var segment in Path.GetRelativePath(root, target).Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            depth++;
            CheckRoot(current);
            if (!directory && current == target)
            {
                if (new FileInfo(current).LinkTarget is not null ||
                    File.Exists(current) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidOperationException("Storage cannot follow a redirected file.");
                break;
            }
            if (create)
            {
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(current);
                else Directory.CreateDirectory(current, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                CheckRoot(current);
            }
            if (directory && depth >= 2 && !OperatingSystem.IsWindows() && Directory.Exists(current))
            {
                const UnixFileMode shared = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
                if ((File.GetUnixFileMode(current) & shared) != 0)
                    throw new InvalidOperationException("Assigned storage directories require private permissions.");
            }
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

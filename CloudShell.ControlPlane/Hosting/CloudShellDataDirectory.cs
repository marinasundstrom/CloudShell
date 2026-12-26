using CloudShell.Abstractions.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Runtime.CompilerServices;

namespace CloudShell.ControlPlane.Hosting;

public static class CloudShellDataDirectory
{
    public const string ConfigurationKey = "CloudShell:DataDirectory";

    // Legacy path consumers receive the host configuration. Pin their allocation to
    // the same startup snapshot as providers, even when configuration reloads.
    private static readonly ConditionalWeakTable<IConfiguration, ResourceStorage> Stores = new();

    internal static void Configure(WebApplicationBuilder builder, bool recovery = false)
    {
        var config = builder.Configuration;
        if (!config.GetSection("CloudShell:EnvironmentAccess").Exists() &&
            !config.GetSection("CloudShell:Lifecycle").Exists() &&
            !config.GetSection("CloudShell:ResourceStorage").Exists() &&
            config["CloudShell:EnvironmentId"] is null) return;

        var storage = new ResourceStorage(config, builder.Environment, recovery);
        Stores.Add(config, storage);
        builder.Services.AddSingleton(storage);
        builder.Services.AddSingleton<IResourceStorage>(storage);
        builder.Services.AddScoped<IUserStorage, UserStorage>();
    }

    internal static ResourceStorage? Storage(IConfiguration configuration) =>
        Stores.TryGetValue(configuration, out var store) ? store : null;

    public static string ResolveRoot(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (Storage(configuration) is { } storage) return storage.GetStateDirectory("control-plane");

        var configuredPath = configuration[ConfigurationKey];
        var root = string.IsNullOrWhiteSpace(configuredPath)
            ? environment.ContentRootPath
            : ResolvePath(configuredPath, environment.ContentRootPath);
        Directory.CreateDirectory(root);
        return root;
    }

    public static string ResolvePath(
        string path,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Storage(configuration) is { } storage) return storage.ControlPlanePath(path);

        return Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(path, ResolveRoot(configuration, environment));
    }

    private static string ResolvePath(string path, string basePath) =>
        Path.IsPathRooted(path)
            ? path
            : Path.GetFullPath(path, basePath);
}

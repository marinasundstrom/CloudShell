using System.Collections.ObjectModel;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.ControlPlane.Client;

/// <summary>Administrator-configured destinations, not a user authorization catalog.</summary>
public sealed class ControlPlaneEnvironmentCatalog
{
    private readonly IReadOnlyDictionary<string, ControlPlaneEnvironmentConnection> connections;

    public ControlPlaneEnvironmentCatalog(ControlPlaneEnvironmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Environments);
        var entries = new Dictionary<string, ControlPlaneEnvironmentConnection>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in options.Environments)
        {
            ArgumentNullException.ThrowIfNull(entry);
            var id = RequireIdentifier(entry.Id, "Environment ID");
            var name = entry.DisplayName?.Trim();
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException($"Environment '{id}' requires a display name.", nameof(options));
            var address = entry.BaseAddress;
            if (address is null || !address.IsAbsoluteUri ||
                (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp) ||
                !string.IsNullOrEmpty(address.UserInfo) || !string.IsNullOrEmpty(address.Query) ||
                !string.IsNullOrEmpty(address.Fragment))
                throw new ArgumentException($"Environment '{id}' requires an HTTP(S) base address without credentials, query, or fragment.", nameof(options));
            // Relative API routes must append to a reverse-proxy base path, not replace it.
            address = new Uri(address.AbsoluteUri.TrimEnd('/') + "/");
            var profile = RequireIdentifier(entry.ConnectionProfile, "Connection profile");
            if (!entries.TryAdd(id, new(id, name, address, profile)))
                throw new ArgumentException($"Duplicate environment ID '{id}'.", nameof(options));
        }

        var defaultId = options.DefaultEnvironmentId?.Trim();
        if (string.IsNullOrEmpty(defaultId))
        {
            if (entries.Count > 1)
                throw new ArgumentException("Multiple environments require an explicit default environment ID.", nameof(options));
            DefaultEnvironment = entries.Values.SingleOrDefault();
        }
        else
        {
            if (!entries.TryGetValue(defaultId, out var selected))
                throw new ArgumentException("The default environment must be a registered destination.", nameof(options));
            DefaultEnvironment = selected;
        }
        connections = new ReadOnlyDictionary<string, ControlPlaneEnvironmentConnection>(entries);
        Environments = Array.AsReadOnly(entries.Values.ToArray());
    }

    /// <summary>Empty means the host retains its existing local/single-connection behavior.</summary>
    public IReadOnlyList<ControlPlaneEnvironmentConnection> Environments { get; }
    public ControlPlaneEnvironmentConnection? DefaultEnvironment { get; }

    /// <summary>Resolves an allow-listed destination. Callers must separately authorize access.</summary>
    public bool TryGet(string id, out ControlPlaneEnvironmentConnection? environment) =>
        connections.TryGetValue(id, out environment);

    private static string RequireIdentifier(string? value, string label)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 100 ||
            !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new ArgumentException($"{label} must contain 1–100 ASCII letters, digits, dots, underscores, or hyphens.");
        return value;
    }
}

/// <summary>Immutable connection metadata. Secrets belong to the server-side connection profile.</summary>
public sealed record ControlPlaneEnvironmentConnection(string Id, string DisplayName, Uri BaseAddress, string ConnectionProfile);

public sealed class ControlPlaneEnvironmentOptions
{
    public const string SectionName = "CloudShell:EnvironmentConnections";
    public string? DefaultEnvironmentId { get; set; }
    public List<ControlPlaneEnvironmentEntry> Environments { get; set; } = [];
}

public sealed class ControlPlaneEnvironmentEntry
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public Uri? BaseAddress { get; set; }
    public string ConnectionProfile { get; set; } = "";
}

public static class ControlPlaneEnvironmentServiceCollectionExtensions
{
    /// <summary>Registers a validated snapshot without replacing existing Control Plane services.</summary>
    public static IServiceCollection AddControlPlaneEnvironmentCatalog(this IServiceCollection services,
        Action<ControlPlaneEnvironmentOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        var options = new ControlPlaneEnvironmentOptions();
        configure(options);
        return services.AddSingleton(new ControlPlaneEnvironmentCatalog(options));
    }
}

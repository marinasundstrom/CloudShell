using CloudShell.Abstractions.Hosting;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CloudShell.Abstractions.ResourceManager;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Providers;

// Persist operator intent separately from worker count. A sleeping app can be armed with no containers.
internal sealed class ContainerScalingActivationStore
{
    internal sealed record Activation(string ResourceId, string RevisionId);
    private readonly string directory;

    public ContainerScalingActivationStore(IConfiguration configuration, IHostEnvironment? host,
        ResourceEnvironmentScope? environment, string? nameScope, IResourceStorage? storage = null)
    {
        var root = host?.ContentRootPath ?? Directory.GetCurrentDirectory();
        var configured = configuration["CloudShell:DataDirectory"];
        var dataRoot = string.IsNullOrWhiteSpace(configured) ? root : Path.GetFullPath(configured, root);
        environment ??= ResourceEnvironmentScope.Create(root, host?.EnvironmentName ?? Environments.Production,
            configuration["CloudShell:InstanceId"], configuration["CloudShell:EnvironmentId"]);
        var scope = JsonSerializer.Serialize(new[] { environment.InstanceId, environment.EnvironmentId,
            nameScope ?? configuration["CloudShell:RuntimeNameScope"] });
        directory = storage?.GetStateDirectory("container-scaling", scope)
            ?? Path.Combine(dataRoot, "Data", "container-scaling", Hash(scope));
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private string PathFor(string id) => Path.Combine(directory, Hash(id.ToUpperInvariant()) + ".json");

    public string[] Files() => Directory.Exists(directory) ? Directory.GetFiles(directory, "*.json") : [];
    public static Activation Read(string path) => JsonSerializer.Deserialize<Activation>(File.ReadAllText(path))
        ?? throw new InvalidDataException("Invalid container scaling activation record.");

    public bool IsArmed(string id) => File.Exists(PathFor(id));

    public void Arm(string id, string revision)
    {
        Directory.CreateDirectory(directory);
        var target = PathFor(id);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Activation(id, revision)));
            File.Move(temporary, target, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public void Disarm(string id, string? revision)
    {
        var path = PathFor(id);
        if (File.Exists(path) && (revision is null || Read(path).RevisionId == revision)) File.Delete(path);
    }
}

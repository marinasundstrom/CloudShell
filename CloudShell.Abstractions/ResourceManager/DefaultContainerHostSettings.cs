namespace CloudShell.Abstractions.ResourceManager;

public sealed record DefaultContainerHostSettings(
    ContainerHostKind Kind = ContainerHostKind.Docker,
    string? Endpoint = null,
    string? ServiceHost = null,
    string? PortBindAddress = null);

public sealed record DefaultContainerHostSettingsSnapshot(
    DefaultContainerHostSettings Saved,
    DefaultContainerHostSettings Effective,
    IReadOnlyList<string> ConfiguredFields)
{
    public bool CanConfigure { get; init; }
}

public sealed record DefaultContainerHostSettingsResult(
    DefaultContainerHostSettingsSnapshot? Settings,
    IReadOnlyList<string> Errors)
{
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>Shared Control Plane defaults for the implicit container host.</summary>
public interface IDefaultContainerHostSettingsManager
{
    Task<DefaultContainerHostSettingsSnapshot> GetAsync(CancellationToken cancellationToken = default);
    Task<DefaultContainerHostSettingsResult> SaveAsync(
        DefaultContainerHostSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>Effective host defaults consumed by provider runtime adapters.</summary>
public interface IDefaultContainerHostSettingsProvider
{
    DefaultContainerHostSettings Get();
}

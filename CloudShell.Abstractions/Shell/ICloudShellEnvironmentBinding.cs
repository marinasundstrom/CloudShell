namespace CloudShell.Abstractions.Shell;

/// <summary>One authorized destination per request or interactive shell scope.</summary>
public interface ICloudShellEnvironmentBinding
{
    string? DisplayName { get; }
    event Action? Invalidated;
    Task<bool> BindAsync(Uri location, CancellationToken cancellationToken = default);
}

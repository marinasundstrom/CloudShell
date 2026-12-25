namespace CloudShell.Abstractions.Shell;

/// <summary>Optional capability of a routed binding. Only admitted shell choices are exposed.</summary>
public interface ICloudShellEnvironmentSwitcher
{
    Task<IReadOnlyList<EnvironmentChoice>> ListChoicesAsync(CancellationToken cancellationToken = default);

    /// <summary>Recheck admission before asking the shell to release unsaved work.</summary>
    Task<EnvironmentSwitchResult> SwitchAsync(string id, Func<CancellationToken, Task<bool>> confirm,
        CancellationToken cancellationToken = default);

    /// <summary>Set only when an approved switch ends this binding. The destination must admit a new circuit.</summary>
    Uri? NextOrigin { get; }
}

public sealed record EnvironmentChoice(string Id, string DisplayName, bool IsCurrent);

public enum EnvironmentSwitchResult { Unavailable, Stayed, Departing }

namespace CloudShell.Abstractions.ResourceManager;

public sealed class ResourceConfigurationContext(string resourceId)
{
    private Func<CancellationToken, Task<ResourceProcedureResult>>? applyHandler;

    public string ResourceId { get; } = resourceId;

    private long revision;
    public bool HasChanges { get; private set; }

    /// <summary>Report changes made outside ordinary input and change events.</summary>
    public void MarkChanged()
    {
        if (!CanApply) return;
        revision++;
        if (HasChanges) return;
        HasChanges = true;
        StateChanged?.Invoke();
    }

    public bool CanApply => applyHandler is not null;

    public event Action? StateChanged;

    public void SetApplyHandler(Func<CancellationToken, Task<ResourceProcedureResult>> handler)
    {
        applyHandler = handler;
        StateChanged?.Invoke();
    }

    public static ResourceProcedureResult Rejected(string message, IReadOnlyList<ResourceProcedureSignal>? signals = null) =>
        new(message, signals: signals?.Any(s => s.Severity == ResourceSignalSeverity.Error) == true
            ? signals : [.. signals ?? [], ResourceProcedureSignal.Error(message)]);

    public async Task<ResourceProcedureResult> ApplyAsync(CancellationToken cancellationToken = default)
    {
        if (applyHandler is null) return ResourceProcedureResult.Completed("No changes to apply.");
        var submitted = revision;
        var result = await applyHandler(cancellationToken);
        if (HasChanges && revision == submitted && !result.Signals.Any(s => s.Severity == ResourceSignalSeverity.Error))
        {
            HasChanges = false;
            StateChanged?.Invoke();
        }
        return result;
    }
}

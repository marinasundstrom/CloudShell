namespace CloudShell.Components;

/// <summary>Coalesces polls for one selection on the Blazor renderer context.</summary>
public sealed class PanelRefresh : IDisposable
{
    private CancellationTokenSource? pending;
    private bool disposed;

    public bool IsLoading => pending is not null;

    /// <summary>Cancel before changing the selection. The next read can start immediately.</summary>
    public void Cancel()
    {
        // Detach first so a provider that ignores cancellation cannot block the next selection.
        var previous = pending;
        pending = null;
        previous?.Cancel();
    }

    /// <summary>Skip overlapping reads. Check the token before publishing a result.
    /// Returns false for skipped or cancelled reads. Other errors propagate to the caller.</summary>
    public async Task<bool> TryLoadAsync(Func<CancellationToken, Task> load)
    {
        if (disposed || IsLoading) return false;

        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            await load(request.Token);
            return !request.IsCancellationRequested;
        }
        catch (Exception) when (request.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            if (ReferenceEquals(pending, request)) pending = null;
        }
    }

    public void Dispose()
    {
        disposed = true;
        Cancel();
    }
}

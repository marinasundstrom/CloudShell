namespace CloudShell.Hosting.Observability;

/// <summary>Coalesces polls for one selection on the Blazor renderer context.</summary>
internal sealed class TelemetryRefresh : IDisposable
{
    private CancellationTokenSource? pending;
    private bool disposed;

    public bool IsLoading => pending is not null;

    public void Cancel()
    {
        // Detach first so a provider that ignores cancellation cannot block the next selection.
        var previous = pending;
        pending = null;
        previous?.Cancel();
    }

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

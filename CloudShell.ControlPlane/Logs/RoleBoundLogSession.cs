using System.Runtime.CompilerServices;
using CloudShell.Abstractions.Logs;

namespace CloudShell.ControlPlane.Logs;

// A combined stream must stop as a unit. Continuing with a subset of its
// sources would silently change the caller's selection.
internal sealed class RoleBoundLogSession(ILogSession inner, CancellationToken changed, IDisposable watch) : ILogSession
{
    public string Id => inner.Id;
    public IReadOnlyList<string> SourceIds => inner.SourceIds;
    public LogSourceSessionStatus Status => changed.IsCancellationRequested ? LogSourceSessionStatus.Closed : inner.Status;

    public async Task<IReadOnlyList<LogSessionEntry>> ReadAsync(int maxEntries = 200, DateTimeOffset? before = null,
        CancellationToken cancellationToken = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(changed, cancellationToken);
        try
        {
            lifetime.Token.ThrowIfCancellationRequested();
            var entries = await inner.ReadAsync(maxEntries, before, lifetime.Token);
            lifetime.Token.ThrowIfCancellationRequested();
            return entries;
        }
        catch (OperationCanceledException) when (changed.IsCancellationRequested)
        {
            throw new UnauthorizedAccessException("Role grants changed. Open a new log session.");
        }
    }

    public async IAsyncEnumerable<LogSessionEntry> StreamAsync(int initialEntries = 50,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(changed, cancellationToken);
        if (changed.IsCancellationRequested) yield break;
        await using var entries = inner.StreamAsync(initialEntries, lifetime.Token).GetAsyncEnumerator();
        while (!changed.IsCancellationRequested)
        {
            bool available;
            try { available = await entries.MoveNextAsync(); }
            catch (OperationCanceledException) when (changed.IsCancellationRequested) { yield break; }
            if (!available || changed.IsCancellationRequested) yield break;
            yield return entries.Current;
        }
    }

    public ValueTask DisposeAsync()
    {
        watch.Dispose();
        return inner.DisposeAsync();
    }
}

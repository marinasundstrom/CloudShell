using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.ControlPlane.Providers.UI.RabbitMQ.Pages;

internal sealed class BrokerPanelSnapshot<T> : IDisposable where T : class
{
    private CancellationTokenSource? request;
    private string? resourceId;
    private bool disposed;

    public T? Data { get; private set; }
    public bool IsLoading => request is not null;
    public bool Failed { get; private set; }
    public bool Unsupported { get; private set; }

    public async Task LoadAsync(string? id, IResourceManager manager,
        Func<Resource, CancellationToken, Task<T>> read, Func<T, bool> succeeded)
    {
        if (disposed) return;
        if (resourceId != id)
        {
            resourceId = id;
            Data = null;
            Failed = Unsupported = false;
            request?.Cancel();
        }
        else if (IsLoading) return;

        using var current = new CancellationTokenSource();
        request = current;
        try
        {
            var broker = string.IsNullOrWhiteSpace(id) ? null : await manager.GetResourceAsync(id, current.Token);
            if (current.IsCancellationRequested) return;
            Unsupported = broker is not null && !BuiltInProviderResourceUiTypes.IsRabbitMQ(broker.EffectiveTypeId);
            if (broker is null || Unsupported)
            {
                Data = null;
                Failed = broker is null;
                return;
            }

            var result = await read(broker, current.Token);
            if (current.IsCancellationRequested) return;
            Failed = !succeeded(result);
            if (!Failed) Data = result;
        }
        catch (Exception)
        {
            if (!current.IsCancellationRequested) Failed = true;
        }
        finally
        {
            if (ReferenceEquals(request, current)) request = null;
        }
    }

    public void Dispose()
    {
        disposed = true;
        request?.Cancel();
    }
}

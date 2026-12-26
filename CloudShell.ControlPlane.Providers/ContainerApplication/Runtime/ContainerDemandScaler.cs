using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace CloudShell.ControlPlane.Providers;

// The listener outlives the workers. Only the reconciliation loop changes capacity.
internal sealed class ContainerDemandScaler(
    ContainerScalingRules initialRules, int? port, Func<int, Uri> backend,
    Func<int, CancellationToken, Task> start, Func<int, CancellationToken, Task> stop,
    Func<ContainerScalingRules, CancellationToken, Task<(long Ready, long Processing)?>> readQueue,
    ILogger logger, Func<int, CancellationToken, Task>? remove = null) : IAsyncDisposable
{
    public string? RevisionId { get; init; }
    private volatile ContainerScalingRules rules = initialRules;
    public ContainerScalingRules Rules => rules;

    public void UpdateRules(ContainerScalingRules updated)
    {
        if (updated.ValidationError is { } error) throw new InvalidOperationException(error);
        if (updated.RequestsPerReplica > 0 && port is null)
            throw new InvalidOperationException("Request scaling requires a published HTTP endpoint.");
        if (port.HasValue) _ = backend(updated.MaxReplicas);
        lock (gate)
        {
            rules = updated;
            lastSample = null;
            if (wake.CurrentCount == 0) wake.Release();
        }
    }

    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim wake = new(0, 1);
    private readonly object gate = new();
    private readonly HttpMessageInvoker transport = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false
    });
    private WebApplication? listener;
    private Task? loop, polling;
    private (long Ready, long Processing)? lastSample;
    public int WorkerCount { get { lock (gate) return workers; } }
    private int workers, requests, highestOrdinal;
    private uint next;
    private long lastRequestCompleted;
    private readonly Dictionary<int, int> activeRequests = [];
    private TaskCompletionSource firstWorker = NewSignal();
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task StartAsync(CancellationToken token)
    {
        if (port.HasValue)
        {
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { Args = [] });
            builder.WebHost.UseKestrel();
            builder.Services.AddRouting();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port.Value));
            builder.Services.AddHttpForwarder();
            listener = builder.Build();
            var forwarder = listener.Services.GetRequiredService<IHttpForwarder>();
            listener.UseWebSockets();
            listener.Run(context => ForwardAsync(context, forwarder));
            await listener.StartAsync(token);
        }
        loop = RunAsync(lifetime.Token);
        polling = PollAsync(lifetime.Token);
    }

    private async Task ForwardAsync(HttpContext context, IHttpForwarder forwarder)
    {
        Task ready;
        lock (gate)
        {
            if (rules.RequestsPerReplica == 0 && workers == 0)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
            requests++;
            ready = firstWorker.Task;
            if (wake.CurrentCount == 0) wake.Release();
        }
        int ordinal = 0;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            await ready.WaitAsync(timeout.Token);
            lock (gate)
            {
                ordinal = 1 + (int)(next++ % workers);
                activeRequests[ordinal] = activeRequests.GetValueOrDefault(ordinal) + 1;
            }
            await forwarder.SendAsync(context, backend(ordinal).AbsoluteUri, transport, ForwarderRequestConfig.Empty);
        }
        catch (OperationCanceledException) when (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
        finally
        {
            lock (gate)
            {
                requests--;
                if (ordinal > 0 && --activeRequests[ordinal] == 0) activeRequests.Remove(ordinal);
                lastRequestCompleted = Stopwatch.GetTimestamp();
            }
        }
    }

    private async Task PollAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            var observedRules = rules;
            if (observedRules.MessagesPerReplica == 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), token);
                continue;
            }
            (long Ready, long Processing)? sample = null;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                sample = await readQueue(observedRules, timeout.Token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Unable to read container app scaling demand");
            }
            lock (gate)
            {
                if (ReferenceEquals(observedRules, rules)) lastSample = sample;
                if (wake.CurrentCount == 0) wake.Release();
            }
            await Task.Delay(TimeSpan.FromSeconds(1), token);
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        long? belowTargetSince = null;
        while (!token.IsCancellationRequested)
        {
            try
            {
                int desired;
                bool canShrink;
                lock (gate)
                {
                    desired = rules.Desired(requests, lastSample?.Ready ?? 0);
                    canShrink = rules.MessagesPerReplica == 0 || lastSample?.Processing == 0;
                    if (lastSample?.Processing > 0) desired = Math.Max(1, desired);
                }
                if (desired < workers && canShrink)
                {
                    belowTargetSince ??= Stopwatch.GetTimestamp();
                    if (Stopwatch.GetElapsedTime(belowTargetSince.Value).TotalSeconds >= rules.IdleSeconds)
                    {
                        int retiring = 0;
                        lock (gate)
                        {
                            bool canSleep = requests == 0 &&
                                (lastRequestCompleted == 0 || Stopwatch.GetElapsedTime(lastRequestCompleted).TotalSeconds >= rules.IdleSeconds);
                            if ((workers > 1 || canSleep) && !activeRequests.ContainsKey(workers) &&
                                rules.Desired(requests, lastSample?.Ready ?? 0) < workers &&
                                (rules.MessagesPerReplica == 0 || lastSample?.Processing == 0))
                            {
                                retiring = workers--;
                                if (workers == 0) firstWorker = NewSignal();
                            }
                        }
                        if (retiring > 0)
                        {
                            try { await stop(retiring, token); }
                            catch
                            {
                                lock (gate) { workers++; firstWorker.TrySetResult(); }
                                throw;
                            }
                        }
                    }
                }
                else
                {
                    belowTargetSince = null;
                    while (workers < desired)
                    {
                        highestOrdinal = Math.Max(highestOrdinal, workers + 1);
                        await start(workers + 1, token);
                        lock (gate)
                        {
                            workers++;
                            firstWorker.TrySetResult();
                            desired = rules.Desired(requests, lastSample?.Ready ?? 0);
                        }
                    }
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                belowTargetSince = null;
                logger.LogWarning(ex, "Container app scaling reconciliation will retry");
            }

            try { await wake.WaitAsync(TimeSpan.FromSeconds(1), token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync();
        if (loop is not null)
        {
            try { await Task.WhenAll(loop, polling ?? Task.CompletedTask); }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
        if (listener is not null)
        {
            await listener.StopAsync();
            await listener.DisposeAsync();
        }
        for (var ordinal = remove is null ? workers : highestOrdinal; ordinal > 0; ordinal--)
            await (remove ?? stop)(ordinal, CancellationToken.None);
        transport.Dispose();
        lifetime.Dispose();
        wake.Dispose();
    }
}

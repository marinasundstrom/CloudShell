using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Observability;
using CloudShell.Hosting.Components.Pages.Observability;
using Microsoft.Extensions.Logging.Abstractions;

namespace CloudShell.Abstractions.Tests;

public sealed class TraceExplorerFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedQueryIsSafeAndCanBeRetried(bool forbidden)
    {
        var manager = new RecordingTraceManager { Failure = forbidden
            ? new UnauthorizedAccessException("private provider detail")
            : new HttpRequestException("private provider detail") };
        using var explorer = Create(manager);
        await Load(explorer);
        var error = Assert.IsType<string>(Get(explorer, "LoadError"));
        Assert.DoesNotContain("private provider detail", error);
        Assert.Contains(forbidden ? "permissions" : "Control Plane", error);
        manager.Failure = null;
        await Load(explorer);
        Assert.Null(Get(explorer, "LoadError"));
        Assert.Equal(2, manager.Reads);
    }

    [Fact]
    public async Task SourceChangeDiscardsOldFailureAndLoadsNewSelection()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var manager = new RecordingTraceManager { Pending = pending.Task };
        using var explorer = Create(manager);
        var load = Load(explorer);
        typeof(TraceExplorer).GetField("SelectionVersion", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(explorer, 1);
        manager.Pending = null;
        pending.SetException(new HttpRequestException("old source failed"));
        await load;
        Assert.Null(Get(explorer, "LoadError"));
        Assert.Equal(2, manager.Reads);
    }

    [Fact]
    public async Task DisposedExplorerIgnoresPendingFailure()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<TraceSpan>>();
        var manager = new RecordingTraceManager { Pending = pending.Task };
        var explorer = Create(manager);
        var load = Load(explorer);
        explorer.Dispose();
        pending.SetException(new HttpRequestException("late failure"));
        await load;
        Assert.Null(Get(explorer, "LoadError"));
    }

    private static TraceExplorer Create(ITraceManager manager)
    {
        var explorer = new TraceExplorer();
        Set(explorer, "TraceManager", manager);
        Set(explorer, "Logger", NullLogger<TraceExplorer>.Instance);
        Set(explorer, "ResourcesLoaded", true);
        return explorer;
    }
    private static Task Load(TraceExplorer explorer) => (Task)typeof(TraceExplorer)
        .GetMethod("LoadSpansAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(explorer, null)!;
    private static void Set(object target, string name, object value) => typeof(TraceExplorer)
        .GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static object? Get(object target, string name) => typeof(TraceExplorer)
        .GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);
    private sealed class RecordingTraceManager : ITraceManager
    {
        public Exception? Failure;
        public Task<IReadOnlyList<TraceSpan>>? Pending;
        public int Reads;
        public Task<IReadOnlyList<TraceSpan>> ListTraceSpansAsync(TraceQuery? query = null, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Pending ?? (Failure is null ? Task.FromResult<IReadOnlyList<TraceSpan>>([]) : Task.FromException<IReadOnlyList<TraceSpan>>(Failure));
        }
        public Task IngestTraceSpansAsync(IEnumerable<TraceSpan> spans, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

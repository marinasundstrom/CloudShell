using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.Logs;
using CloudShell.Hosting.Components.Pages.Logs;
using Microsoft.Extensions.Logging.Abstractions;

namespace CloudShell.Abstractions.Tests;

public sealed class LogExplorerFailureTests
{
    [Fact]
    public async Task StartingUnavailableStreamReportsRecoverableError()
    {
        var explorer = new LogExplorer();
        Set(explorer, "LogManager", new UnavailableLogManager());
        Set(explorer, "Logger", NullLogger<LogExplorer>.Instance);
        var source = new LogSource("console", "Console", "Provider", "App", LogSourceKind.Resource,
            Capabilities: LogSourceCapabilities.Read | LogSourceCapabilities.Stream);

        var start = typeof(LogExplorer).GetMethod("StartStreamingAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)start.Invoke(explorer, [source])!;

        var error = (string?)Get(explorer, "ReadError");
        Assert.Contains("Control Plane", error);
        Assert.DoesNotContain("private provider detail", error);
        Assert.Equal(false, Get(explorer, "IsStreaming"));
        await explorer.DisposeAsync();
    }

    private static void Set(object target, string name, object value) =>
        typeof(LogExplorer).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static object? Get(object target, string name) =>
        typeof(LogExplorer).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target);

    private sealed class UnavailableLogManager : ILogManager
    {
        public Task<IReadOnlyList<LogSource>> ListLogSourcesAsync(LogQuery? query = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LogSource>>([]);
        public Task<LogSource?> GetLogSourceAsync(string logSourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<LogSource?>(null);
        public ValueTask<ILogSession?> OpenLogSessionAsync(LogSessionOptions options, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<ILogSession?>(new HttpRequestException("private provider detail"));
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CloudShell.ControlPlane.Providers;

public sealed class DevTunnelRuntimeOptions
{
    public string ExecutablePath { get; set; } = "devtunnel";
    public TimeSpan StartupTimeout { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Hosts temporary tunnels using an explicitly installed and authenticated CLI.</summary>
public sealed class DevTunnelCliRuntime(DevTunnelRuntimeOptions options) : IEndpointTunnelRuntime
{
    public async ValueTask<IEndpointTunnelSession> StartAsync(
        Uri target, bool allowAnonymous, CancellationToken cancellationToken)
    {
        ValidateTarget(target);
        if (options.StartupTimeout <= TimeSpan.Zero || options.StartupTimeout > TimeSpan.FromMinutes(5))
            throw new InvalidOperationException("Tunnel startup timeout must be between zero and five minutes.");
        var startInfo = new ProcessStartInfo(options.ExecutablePath)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("host");
        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add(target.Port.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--protocol");
        startInfo.ArgumentList.Add(target.Scheme);
        if (allowAnonymous) startInfo.ArgumentList.Add("--allow-anonymous");
        var process = new Process { StartInfo = startInfo };
        Session? session = null;
        try
        {
            if (!process.Start()) throw new InvalidOperationException();
            process.StandardInput.Close();
            session = new Session(process, target.Port);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.StartupTimeout);
            await session.Ready.WaitAsync(timeout.Token).ConfigureAwait(false);
            if (!session.IsRunning) throw new InvalidOperationException();
            return session;
        }
        catch
        {
            if (session is not null) await session.DisposeAsync().ConfigureAwait(false);
            else process.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            // CLI output can contain credentials. Never forward it in exceptions or logs.
            throw new InvalidOperationException("Dev Tunnels did not become ready. Verify the CLI is installed, log in with 'devtunnel user login' on the execution host, and check network connectivity.");
        }
    }

    public static void ValidateTarget(Uri target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!target.IsAbsoluteUri || target.Scheme is not ("http" or "https") ||
            !target.IsLoopback || target.Host is not ("localhost" or "127.0.0.1" or "[::1]") || target.AbsolutePath != "/" ||
            target.UserInfo.Length != 0 || target.Query.Length != 0 || target.Fragment.Length != 0)
            throw new InvalidOperationException("Dev Tunnels requires a loopback HTTP(S) origin on the execution host.");
    }

    public static Uri? ParsePublicAddress(string line, int targetPort)
    {
        var match = Regex.Match(line, @"^Hosting port (\d+) at (.+)$",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        if (!match.Success || !int.TryParse(match.Groups[1].Value, out var port) || port != targetPort)
            return null;

        // The CLI can print both port-based and hostname-based forwarding URLs,
        // followed by an inspector URL. Only consider the forwarding section.
        var forwarding = match.Groups[2].Value.Split(" and inspect it at ", StringSplitOptions.None)[0];
        var addresses = new List<Uri>();
        foreach (var candidate in forwarding.Split(',', StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" || !uri.Host.EndsWith(".devtunnels.ms", StringComparison.OrdinalIgnoreCase) ||
                uri.Host.Split('.')[0].EndsWith("-inspect", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath != "/" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return null;
            addresses.Add(uri);
        }
        return addresses.FirstOrDefault(uri => uri.IsDefaultPort) ?? addresses.FirstOrDefault();
    }

    private sealed class Session : IEndpointTunnelSession
    {
        private readonly Process _process;
        private readonly TaskCompletionSource<Uri> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _output;
        private readonly Task _error;
        private readonly Task _exit;
        private int _disposed;
        public Session(Process process, int port)
        {
            _process = process;
            _output = ReadAsync(process.StandardOutput, port);
            _error = ReadAsync(process.StandardError, port);
            _exit = ObserveExitAsync();
        }
        public Task Ready => _ready.Task;
        public Uri PublicAddress => _ready.Task.GetAwaiter().GetResult();
        public bool IsRunning
        {
            get
            {
                try { return Volatile.Read(ref _disposed) == 0 && !_process.HasExited; }
                catch (InvalidOperationException) { return false; }
            }
        }
        private async Task ReadAsync(StreamReader reader, int port)
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                if (ParsePublicAddress(line, port) is { } address) _ready.TrySetResult(address);
        }
        private async Task ObserveExitAsync()
        {
            await _process.WaitForExitAsync().ConfigureAwait(false);
            _ready.TrySetException(new InvalidOperationException("Tunnel process exited."));
        }
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try
            {
                await ProcessRuntimeSupervision.StopProcessAsync(_process, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                await Task.WhenAll(_output, _error, _exit).ConfigureAwait(false);
            }
            finally { _process.Dispose(); }
        }
    }
}

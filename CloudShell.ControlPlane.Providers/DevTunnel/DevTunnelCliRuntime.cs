using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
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
    public ValueTask<IEndpointTunnelSession> StartAsync(Uri target, bool allowAnonymous, CancellationToken cancellationToken) =>
        StartAsync(target, new EndpointTunnelConfiguration(Access: allowAnonymous ? "public" : "restricted"), cancellationToken);

    public async ValueTask<IEndpointTunnelSession> StartAsync(
        Uri target, EndpointTunnelConfiguration configuration, CancellationToken cancellationToken)
    {
        if (configuration.Validate() is { } error) throw new InvalidOperationException(error);
        ValidateTarget(target);
        if (options.StartupTimeout <= TimeSpan.Zero || options.StartupTimeout > TimeSpan.FromMinutes(5))
            throw new InvalidOperationException("Tunnel startup timeout must be between zero and five minutes.");
        var startInfo = new ProcessStartInfo(options.ExecutablePath)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("host");
        startInfo.ArgumentList.Add("--host-header");
        startInfo.ArgumentList.Add("unchanged");
        startInfo.ArgumentList.Add("--origin-header");
        startInfo.ArgumentList.Add("unchanged");
        if (configuration.UrlMode == "reserved")
        {
            await VerifyReservationAsync(target, configuration, cancellationToken).ConfigureAwait(false);
            startInfo.ArgumentList.Add(configuration.ReservationId!);
        }
        else
        {
            startInfo.ArgumentList.Add("-p");
            startInfo.ArgumentList.Add(target.Port.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--protocol");
            startInfo.ArgumentList.Add(target.Scheme);
            if (configuration.Access == "public") startInfo.ArgumentList.Add("--allow-anonymous");
        }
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

    private async Task VerifyReservationAsync(Uri target, EndpointTunnelConfiguration configuration, CancellationToken cancellationToken)
    {
        try
        {
            var tunnel = await QueryAsync(["show", configuration.ReservationId!, "--json"], cancellationToken);
            var ports = await QueryAsync(["port", "list", configuration.ReservationId!, "--json"], cancellationToken);
            ValidateReservation(tunnel, ports, target, configuration.Access);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch
        {
            throw new InvalidOperationException("The reserved tunnel could not be verified. Check login, reservation ID, its single matching port and protocol, and the requested access policy. No temporary tunnel was created.");
        }
    }

    private async Task<string> QueryAsync(string[] arguments, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.StartupTimeout);
        var info = new ProcessStartInfo(options.ExecutablePath)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, CreateNoWindow = true
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = info };
        if (!process.Start()) throw new InvalidOperationException();
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            await Task.WhenAll(output, error).ConfigureAwait(false);
            if (process.ExitCode != 0) throw new InvalidOperationException();
            return await output.ConfigureAwait(false);
        }
        finally
        {
            if (!process.HasExited) await ProcessRuntimeSupervision.StopProcessAsync(process, TimeSpan.FromSeconds(5));
        }
    }

    public static void ValidateReservation(string tunnelJson, string portsJson, Uri target, string access)
    {
        using var tunnel = JsonDocument.Parse(tunnelJson);
        using var ports = JsonDocument.Parse(portsJson);
        var items = ports.RootElement;
        if (items.ValueKind == JsonValueKind.Object) items = items.GetProperty("ports");
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() != 1)
            throw new InvalidOperationException("Reserved tunnels must contain exactly the requested port.");
        var port = items[0];
        if (port.GetProperty("portNumber").GetInt32() != target.Port ||
            port.GetProperty("protocol").GetString() != target.Scheme)
            throw new InvalidOperationException("Reserved tunnel port or protocol does not match the target.");
        if (!tunnel.RootElement.TryGetProperty("accessControl", out _))
            throw new InvalidOperationException("Reserved tunnel access policy was not returned.");
        var anonymous = AllowsAnonymous(tunnel.RootElement) | AllowsAnonymous(port);
        if (anonymous != (access == "public"))
            throw new InvalidOperationException("Reserved tunnel access does not match the requested policy.");
    }

    private static bool AllowsAnonymous(JsonElement resource)
    {
        if (!resource.TryGetProperty("accessControl", out var acl) || acl.ValueKind == JsonValueKind.Null) return false;
        var anonymous = false;
        foreach (var entry in acl.GetProperty("entries").EnumerateArray())
        {
            var connect = entry.GetProperty("scopes").EnumerateArray().Any(scope => scope.GetString() == "connect");
            if (!connect) continue;
            // Fail closed on ACL forms whose effective policy cannot be established here.
            if (entry.TryGetProperty("isDeny", out var deny) && deny.GetBoolean())
                throw new InvalidOperationException("Reserved tunnel deny rules require provider-specific access evaluation.");
            if (entry.TryGetProperty("isInverse", out var inverse) && inverse.GetBoolean())
                throw new InvalidOperationException("Inverse access rules require provider-specific access evaluation.");
            var type = entry.GetProperty("type").GetString()?.ToLowerInvariant();
            if (type == "anonymous") anonymous = true;
            else if (type is not ("users" or "groups" or "organizations" or "repositories"))
                throw new InvalidOperationException("Unsupported reserved tunnel access rule.");
        }
        return anonymous;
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
        const string browserPrefix = "Connect via browser: ";
        if (line.StartsWith(browserPrefix, StringComparison.Ordinal))
        {
            var candidate = line[browserPrefix.Length..].Trim();
            if (!Uri.TryCreate(candidate, UriKind.Absolute, out var address) ||
                !address.IsDefaultPort ||
                !address.Host.Split('.')[0].EndsWith($"-{targetPort.ToString(CultureInfo.InvariantCulture)}", StringComparison.Ordinal))
                return null;
            // Reuse the same forwarding-address validation for the newer multiline CLI format.
            return ParsePublicAddress($"Hosting port {targetPort} at {candidate}", targetPort);
        }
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

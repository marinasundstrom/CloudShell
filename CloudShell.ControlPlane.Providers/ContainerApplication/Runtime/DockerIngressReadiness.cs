namespace CloudShell.ControlPlane.Providers;

internal static class DockerIngressReadiness
{
    internal static IReadOnlyList<ResourceHttpProbeSourceDefinition> SelectChecks(
        IReadOnlyList<ResourceHealthCheckDefinition> checks, string endpointName)
    {
        var applicable = checks.Where(check =>
            check.Source.Kind.Equals(ResourceHealthCheckDefinitionValues.Http, StringComparison.OrdinalIgnoreCase) &&
            check.Source.Http is { } http &&
            (string.IsNullOrWhiteSpace(http.EndpointName) ||
                string.Equals(http.EndpointName, endpointName, StringComparison.OrdinalIgnoreCase)) &&
            !string.IsNullOrWhiteSpace(http.Path) &&
            !http.Path.Contains('\\') &&
            !http.Path.StartsWith("//", StringComparison.Ordinal) &&
            (http.Path.StartsWith('/') || !Uri.TryCreate(http.Path, UriKind.Absolute, out _))).ToArray();
        var startup = applicable.Where(check =>
            check.Type.Equals(ResourceHealthCheckDefinitionValues.Startup, StringComparison.OrdinalIgnoreCase) ||
            check.Type.Equals(ResourceHealthCheckDefinitionValues.Readiness, StringComparison.OrdinalIgnoreCase)).ToArray();
        return (startup.Length > 0 ? startup : applicable.Where(check =>
                check.Type.Equals(ResourceHealthCheckDefinitionValues.Health, StringComparison.OrdinalIgnoreCase)))
            .Select(check => check.Source.Http!)
            .ToArray();
    }

    internal static async Task WaitAsync(HttpClient client, Uri endpoint,
        IReadOnlyList<ResourceHttpProbeSourceDefinition> checks, TimeSpan timeout, CancellationToken cancellationToken,
        string? marker = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            foreach (var check in checks)
            {
                var target = new Uri(endpoint, "/" + check.Path.Trim().TrimStart('/'));
                if (!target.Authority.Equals(endpoint.Authority, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The ingress probe must target the published endpoint.");

                while (true)
                {
                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                    attempt.CancelAfter(TimeSpan.FromMilliseconds(check.TimeoutMilliseconds is > 0 ? check.TimeoutMilliseconds.Value : 2000));
                    try
                    {
                        using var response = await client.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, attempt.Token);
                        if (response.IsSuccessStatusCode && (marker is null ||
                            response.Headers.TryGetValues("X-CloudShell-Route", out var routes) && routes.Contains(marker))) break;
                    }
                    catch (HttpRequestException) { }
                    catch (OperationCanceledException) when (!deadline.IsCancellationRequested) { }

                    await Task.Delay(250, deadline.Token);
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"The published HTTP ingress did not pass its startup checks within {timeout.TotalSeconds} seconds.");
        }
    }
}

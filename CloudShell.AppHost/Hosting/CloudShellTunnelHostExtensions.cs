using CloudShell.ControlPlane.Providers;
using CloudShell.ControlPlane.ResourceModel;
using CloudShell.ResourceModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CloudShell.Hosting;

public static class CloudShellTunnelHostExtensions
{
    /// <summary>Registers the authenticated combined host as a local endpoint target after it starts.</summary>
    public static WebApplicationBuilder AddCloudShellTunnelTarget(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(options =>
            options.ForwardedHeaders |= Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto);
        builder.Services.AddHostedService<CloudShellTunnelTargetService>();
        return builder;
    }
}

internal sealed class CloudShellTunnelTargetService(
    IHostApplicationLifetime lifetime, IServer server, IServiceScopeFactory scopes,
    IConfiguration configuration, CloudShellWebUiTunnelTarget targetState, ILogger<CloudShellTunnelTargetService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await started.Task.WaitAsync(stoppingToken);
        try
        {
            using var scope = scopes.CreateScope();
            var services = scope.ServiceProvider;
            var schemes = services.GetRequiredService<IAuthenticationSchemeProvider>();
            if (await schemes.GetDefaultAuthenticateSchemeAsync() is null)
            {
                logger.LogWarning("CloudShell tunnel target requires a configured authentication scheme.");
                return;
            }
            var addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses ?? [];
            var selected = configuration["DevTunnels:CloudShell:LocalAddress"];
            var address = CloudShellWebUiTunnelTarget.SelectBoundAddress(addresses, selected);
            var graph = new ResourceGraphBuilder();
            var target = graph.AddVirtualNetwork("CloudShell WebUI").WithResourceId("cloudshell:webui");
            target.AddEndpoint("webui", address.Scheme, address.Port, "Local");
            target.AddEndpointNetworkMapping("webui", address.AbsoluteUri, exposure: "Local");
            VirtualNetworkResourceDefinitionBuilder? exposure = null;
            if (configuration.GetValue<bool>("DevTunnels:CloudShell:Enabled"))
            {
                var settings = configuration.GetSection("DevTunnels:CloudShell");
                var request = new EndpointTunnelConfiguration(settings["UrlMode"] ?? "temporary", settings["ReservationId"], settings["Access"] ?? "restricted");
                if (request.Validate() is { } error) throw new InvalidOperationException(error);
                var provider = graph.AddDevTunnels("CloudShell sharing").WithResourceId("cloudshell:webui-tunnel");
                if (request.UrlMode == "reserved") provider.WithReservedUrl(request.ReservationId!);
                else provider.WithTemporaryUrl();
                if (request.Access == "public") provider.WithPublicAccess(); else provider.WithRestrictedAccess();
                exposure = graph.AddVirtualNetwork("CloudShell remote access").WithResourceId("cloudshell:webui-remote");
                exposure.ExposeEndpoint("webui-public", target, "webui", provider);
            }
            var result = await services.GetRequiredService<ResourceModelGraphDefinitionApplyService>().ApplyTemplateAsync(
                graph.BuildTemplate("cloudshell-webui-target"), new(),
                ResourceModelGraphDefinitionApplyOptions.CreateMissing.WithoutRuntimeReconciliation(), stoppingToken);
            if (result.HasErrors) throw new InvalidOperationException("CloudShell endpoint registration failed.");
            targetState.Activate(address);
            if (exposure is not null)
            {
                var snapshot = await services.GetRequiredService<ResourceGraphModel>().GetSnapshotAsync(stoppingToken);
                var resolver = services.GetRequiredService<ResourceResolver>();
                var resources = snapshot.Resources.Select(state => resolver.Resolve(state)).ToArray();
                var network = resources.Single(resource => resource.EffectiveResourceId == exposure.EffectiveResourceId);
                var diagnostics = await services.GetRequiredService<IVirtualNetworkEndpointMappingReconciler>()
                    .ReconcileEndpointMappingsAsync(network, new(network, resources), stoppingToken);
                if (diagnostics.Any(diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error))
                    throw new InvalidOperationException("CloudShell remote access did not start.");
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch
        {
            // Avoid logging provider output or host settings, which may contain secrets.
            logger.LogError("CloudShell tunnel setup failed. Check authentication, bound loopback address, tunnel configuration and provider login.");
        }
        finally { targetState.Deactivate(); }
    }
}

using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using CloudShell.ControlPlane.Authentication;
using CloudShell.ControlPlane.Providers.UI.BlobStorage;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Reflection;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests
{
    [Fact]
    public void LocalServerValidatesWithoutARouteAndCannotOpenARoutedConnection()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddBlobStorageConnections();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.IsType<LocalBlobStorageConnection>(scope.ServiceProvider.GetRequiredService<IBlobStorageConnection>());
        var routed = scope.ServiceProvider.GetRequiredKeyedService<IBlobStorageConnection>(typeof(ICloudShellEnvironmentBinding));
        Assert.Null(routed.Connect("cloudshell.blob-container:a", "https://example.test", BlobContainerResourceOperationPermissions.Read));
    }

    [Theory]
    [InlineData(true, true, false, "invoice")]
    [InlineData(false, true, false, "do not have permission")]
    [InlineData(true, false, false, "unavailable")]
    [InlineData(true, true, true, "unavailable")]
    public async Task PaneReadsOnlyFromTrustedAuthorizedEnvironment(bool allowed, bool trusted, bool routed, string expected)
    {
        using var http = await StartAsync();
        Authorize(http);
        (await http.PutAsync(Content, new StringContent("sensitive content"))).EnsureSuccessStatusCode();
        var address = http.BaseAddress!.AbsoluteUri;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, PrerenderJs>();
        ConfigurePane(services, address, trusted, allowed, routed);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var pane = await renderer.RenderComponentAsync<BlobObjects>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(BlobObjects.ResourceId)] = "cloudshell.blob-container:orders" }));
            return pane.ToHtmlString();
        });
        Assert.Contains(expected, html);
        Assert.DoesNotContain("sensitive content", html);
        Assert.DoesNotContain("Delete", html);
        if (!trusted || routed || !allowed) Assert.DoesNotContain("invoice", html);
    }

    private void ConfigurePane(IServiceCollection services, string address, bool trusted, bool allowed,
        bool routed, bool modify = false)
    {
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["CloudShell:BlobStorage:Endpoint"] = trusted ? address : "https://other.example.test",
                ["CloudShell:BlobStorage:Audience"] = Audience
            }).Build());
        services.AddSingleton(Options.Create(new CloudShellAuthenticationOptions
        {
            BuiltInAuthority = new() { Issuer = Issuer, SigningKeyPem = key.ExportPkcs8PrivateKeyPem() }
        }));
        services.AddSingleton<BuiltInAuthorityTokenService>();
        services.AddSingleton<IBlobStorageConnection, LocalBlobStorageConnection>();
        services.AddSingleton<ICloudShellAuthorizationService>(new Authorization(allowed, modify));
        if (routed) services.AddSingleton(DispatchProxy.Create<ICloudShellEnvironmentBinding, Manager>());
        var manager = DispatchProxy.Create<IResourceManager, Manager>();
        ((Manager)(object)manager).Address = address;
        services.AddSingleton(manager);
    }

    private sealed class PrerenderJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new InvalidOperationException();
    }

    public class Manager : DispatchProxy
    {
        public string Address { get; set; } = "";
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name == "get_DisplayName") return "Test";
            if (method?.Name == nameof(IResourceManager.GetResourceGroupForResourceAsync))
                return Task.FromResult<ResourceGroup?>(null);
            if (method?.Name != nameof(IResourceManager.GetResourceAsync)) throw new NotSupportedException();
            const string type = "cloudshell.blob-container";
            return Task.FromResult<Resource?>(new Resource(type + ":orders", "orders", type, type, "local", null,
                [], "1", DateTimeOffset.UtcNow, [], TypeId: type, Attributes: new Dictionary<string, string> { ["endpoint"] = Address }));
        }
    }

    private sealed class Authorization(bool allowed, bool modify) : ICloudShellAuthorizationService
    {
        public bool IsAuthenticated => true;
        public bool HasPermission(string permission) => false;
        public bool CanAccessResourceGroup(string? group, string permission) => false;
        public bool CanAccessResource(string id, string? group, string permission) =>
            allowed && id == "cloudshell.blob-container:orders" && (modify || permission == BlobContainerResourceOperationPermissions.Read);
    }
}

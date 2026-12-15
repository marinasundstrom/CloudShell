using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Abstractions.Shell;
using CloudShell.Hosting.Components.Pages.Resources;
using CloudShell.Hosting.ResourceManager;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CloudShell.Abstractions.Tests;

public sealed class RoutedEditorAdapterTests
{
    [Fact]
    public async Task RoutedEditorsSkipLocalCatalogsAndRegistrationStores()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<ICloudShellEnvironmentBinding>(new Binding());
        services.AddSingleton(DispatchProxy.Create<IResourceManager, AccessControlLoadingTests.UnusedRoutes>());
        services.AddSingleton<ICertificateReferenceCatalog>(_ => throw new InvalidOperationException());
        services.AddSingleton<IResourceRegistrationStore>(_ => throw new InvalidOperationException());
        services.AddSingleton<IResourceAppSettingConfigurationProvider>(_ => throw new InvalidOperationException());
        var catalog = DispatchProxy.Create<ICertificateReferenceCatalog, AccessControlLoadingTests.UnusedRoutes>();
        services.AddKeyedScoped<ICertificateReferenceCatalog>(typeof(ICloudShellEnvironmentBinding), (_, _) => catalog);
        await using var provider = services.BuildServiceProvider();
        Assert.Same(catalog, Assert.Single(provider.GetProviderAdapters<ICertificateReferenceCatalog>()));
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["ResourceId"] = "app" });
            var panel = await renderer.RenderComponentAsync<ResourceEnvironmentVariables>(parameters);
            Assert.Contains("Environment editing requires a local Control Plane.", panel.ToHtmlString());
        });
    }

    private sealed class Binding : ICloudShellEnvironmentBinding
    {
        public string DisplayName => "Test";
        public event Action? Invalidated { add { } remove { } }
        public Task<bool> BindAsync(Uri location, CancellationToken cancellationToken) => Task.FromResult(true);
    }
}

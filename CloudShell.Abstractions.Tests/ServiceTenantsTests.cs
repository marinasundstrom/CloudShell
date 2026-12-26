using CloudShell.Abstractions.Authorization;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Hosting.Authentication;
using CloudShell.Hosting.Components.Pages.Settings;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Security.Claims;

namespace CloudShell.Abstractions.Tests;

public sealed class ServiceTenantsTests
{
    [Theory]
    [InlineData("ServiceAdministrator", true)]
    [InlineData("Administrator", true)]
    [InlineData("ShellAdministrator", false)]
    [InlineData("ControlPlaneAdministrator", false)]
    [InlineData("TenantAdministrator", false)]
    [InlineData("HelpDesk", false)]
    [InlineData("Reader", false)]
    public void StandaloneHostRequiresServicePermission(string role, bool allowed)
    {
        using var services = new ServiceCollection().AddOptions().BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "CloudShell." + role)], "test"))
        };
        var options = services.GetRequiredService<IOptionsMonitor<UiHostRoleOptions>>();
        var accessor = new HttpContextAccessor { HttpContext = context };
        var auth = new UiHostAuthorizationService(accessor, options, ClaimTypes.Role, false);
        var bypass = new UiHostAuthorizationService(accessor, options, ClaimTypes.Role, true);
        foreach (var permission in new[] { CloudShellPermissions.Administration.ReadServiceDirectory,
                     CloudShellPermissions.Administration.ManageTenants, CloudShellPermissions.Administration.ReadUsage })
        {
            Assert.Equal(allowed, auth.HasPermission(permission));
            Assert.False(bypass.HasPermission(permission));
        }
    }

    [Fact]
    public async Task SelectionRequiresConfirmedChangeAndDiscardsStaleDetails()
    {
        var state = new Directory();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddFluentUIComponents();
        services.AddSingleton<IJSRuntime, NoJs>();
        services.AddSingleton(state);
        services.AddSingleton<IServiceAdministration>(state);
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var view = await renderer.RenderComponentAsync<Panel>();
            Assert.Contains("Some destinations", view.ToHtmlString());
            var panel = state.Instance!;
            await panel.Select();
            Assert.Contains("alpha-user", view.ToHtmlString());
            Assert.Contains("cpu-hours", view.ToHtmlString());
            panel.Begin();
            Assert.Contains("Pause invitations for alpha", view.ToHtmlString());
            await panel.Select();
            await panel.Save();
            Assert.False(state.Paused);
            panel.Begin();
            await panel.Save();
            Assert.True(state.Paused);
            Assert.Contains("Resume invitations", view.ToHtmlString());
            state.WrongScope = true;
            await panel.Select();
            Assert.DoesNotContain("alpha-user", view.ToHtmlString());
            Assert.DoesNotContain("Resume invitations", view.ToHtmlString());
            Assert.Contains("Unable to verify", view.ToHtmlString());
        });
    }

    private static readonly ServiceTenantTarget Alpha = new("a", new("team", "alpha", "test"));

    private sealed class Panel : ServiceTenants
    {
        [Inject] private Directory State { get; set; } = default!;
        protected override void OnInitialized() => State.Instance = this;
        public async Task Select() { await LoadAsync(Alpha); StateHasChanged(); }
        public void Begin() { Review(); StateHasChanged(); }
        public async Task Save() { await ConfirmAsync(); StateHasChanged(); }
    }

    private sealed class Directory : IServiceAdministration
    {
        public Panel? Instance;
        public bool WrongScope;
        public bool Paused;
        public bool CanBrowse => true;
        public Task<ServiceTenantCatalog> ListAsync(CancellationToken token) =>
            Task.FromResult(new ServiceTenantCatalog([Alpha], true));
        public Task<ServiceTenantReport?> InspectAsync(string id, CancellationToken token) =>
            Task.FromResult<ServiceTenantReport?>(new(WrongScope ? Alpha.Scope with { TenantId = "beta" } : Alpha.Scope,
                new("alpha", "test", [new("alpha-user", "local", [])]),
                new("alpha", "test", default, default, 1, [new("cpu-hours", null, 1, 5, 5)]), Paused));
        public Task<bool> SetInvitationsPausedAsync(string id, bool paused, CancellationToken token)
        {
            Assert.Equal(Alpha.Id, id);
            Paused = paused;
            return Task.FromResult(true);
        }
    }

    private sealed class NoJs : IJSRuntime
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => throw new InvalidOperationException();
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => throw new InvalidOperationException();
    }
}

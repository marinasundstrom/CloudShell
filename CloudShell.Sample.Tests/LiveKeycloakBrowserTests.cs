using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace CloudShell.Sample.Tests;

public sealed partial class LiveKeycloakDelegationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    [Trait("Category", "BrowserIntegration")]
    public Task ReconnectRetainsProviderViewOnlyForTheOriginalSession() => RunBrowserAsync(deployment: false);

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    [Trait("Category", "BrowserIntegration")]
    public Task ResourceManagerDeploysOnlyInTheAdmittedGroup() => RunBrowserAsync(deployment: true);

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    [Trait("Category", "BrowserIntegration")]
    public async Task ResourceManagerPullsColdDigestsAndServesHealthyRevisions()
    {
        await using var rollout = new LiveContainerRollout();
        liveRollout = rollout;
        await rollout.StartAsync();
        await RunBrowserAsync(deployment: true);
    }

    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "DockerIntegration")]
    [Trait("Category", "BrowserIntegration")]
    public async Task ResourceManagerSwitchesTrafficAndRollsBackUnreadyReplicas()
    {
        await using var rollout = new LiveContainerRollout(staged: true);
        liveRollout = rollout;
        await rollout.StartAsync();
        await RunBrowserAsync(deployment: true);
    }

    private async Task RunBrowserAsync(bool deployment)
    {
        // Keycloak needs an exact callback origin before the shell starts.
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            browserPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=test.localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var connections = new ConnectionTracker();

        await WithShellAsync(async (shell, issuer, test, production, routes, ct) =>
        {
            shell.UseWebSockets();
            shell.Use(async (context, next) =>
            {
                if (context.Request.Path == "/_blazor" && context.WebSockets.IsWebSocketRequest)
                    connections.Sockets.Writer.TryWrite(context);
                await next();
            });
            await shell.StartAsync(ct);
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync();
            await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
            var page = await context.NewPageAsync();
            // Only the interactive layout reads this preference, after prerender.
            await page.AddInitScriptAsync("if (location.hostname === 'test.localhost') localStorage.setItem('cloudshell.navigation.collapsed', 'true')");
            await page.GotoAsync(Shell("test") + AppDetails + "deployment");
            Assert.Equal(issuer + "/protocol/openid-connect/auth", new Uri(page.Url).GetLeftPart(UriPartial.Path));
            await page.FillAsync("#username", "alice");
            await page.FillAsync("#password", alicePassword);
            await page.ClickAsync("#kc-login");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(60));
            var circuit = await connections.Circuits.Reader.ReadAsync(deadline.Token);
            var socket = await connections.Sockets.Reader.ReadAsync(deadline.Token);
            var image = page.GetByText("example/api:test", new() { Exact = true });
            await image.WaitForAsync();
            var toggle = page.Locator("#navmenu-toggle");
            await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");

            if (deployment)
            {
                await VerifyScopedTemplateAsync(page, test);
                return;
            }

            socket.Abort();
            var resumed = await connections.Circuits.Reader.ReadAsync(deadline.Token);
            Assert.Same(circuit, resumed);
            await page.WaitForSelectorAsync("#components-reconnect-modal", new() { State = WaitForSelectorState.Hidden });
            await page.WaitForSelectorAsync("#navmenu-toggle, .account-panel h1");
            Assert.Equal(0, await page.Locator(".account-panel h1").CountAsync());
            await toggle.ClickAsync();
            await page.WaitForSelectorAsync("#navmenu-toggle:not(.collapsed)");
            await image.WaitForAsync();
            Assert.Equal(0, await page.GetByText("example/api:production").CountAsync());

            // The other Control Plane rejects the Test audience. On reconnect
            // this must remove the old view even though the login is unchanged.
            var denied = page.GetByRole(AriaRole.Heading, new() { Name = "Access denied" });
            routes.MisrouteTestAdmission = true;
            (await connections.Sockets.Reader.ReadAsync(deadline.Token)).Abort();
            Assert.Same(circuit, await connections.Circuits.Reader.ReadAsync(deadline.Token));
            await denied.WaitForAsync();
            Assert.Equal(0, await image.CountAsync());
            Assert.Equal(0, await toggle.CountAsync());

            routes.MisrouteTestAdmission = false;
            await page.ReloadAsync();
            await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");
            await image.WaitForAsync();
            await VerifyRegistrationGuardAsync(page);
            await VerifyGroupGuardAsync(page);
            await VerifySwitchAsync(page, routes, production);

            // The inventory polls on the existing circuit. A role change leaves
            // the shell ticket valid and must not require a page load.
            var rows = page.Locator("#resource-inventory .resource-row");
            await rows.First.WaitForAsync();
            // Rows also render during prerender. The picker requires an interactive circuit.
            await page.Locator(".environment-switcher").WaitForAsync();
            var connected = connections.Circuits.Reader.Count;
            SetReaderScope(test, "another-group");
            await page.Locator("#resource-inventory").GetByText("No visible resources").WaitForAsync();
            Assert.Equal(0, await rows.CountAsync());
            await page.Locator(".environment-switcher").WaitForAsync();
            SetReaderScope(test, "*");
            await rows.First.WaitForAsync();
            Assert.Equal(connected, connections.Circuits.Reader.Count);

            await page.GotoAsync(Shell("test") + "/resources/cloudshell.network%3Aorders/details?tab=general%3Aoverview");
            await page.Locator(".environment-switcher").WaitForAsync();
            var access = page.Locator(".my-resource-access");
            await access.GetByRole(AriaRole.Button, new() { Name = "Check my access" }).ClickAsync();
            await access.GetByText("My access • Read").WaitForAsync();
            await access.GetByText("Role CloudShell.Reader grants this permission").First.WaitForAsync();
            await access.GetByText("Role CloudShell.Reader covers all groups").First.WaitForAsync();
            await access.GetByText("Not granted").First.WaitForAsync();
            Assert.Equal(0, await access.Locator(".principal-inspection").CountAsync());
            SetReaderScope(test, "another-group");
            await access.GetByRole(AriaRole.Button, new() { Name = "Refresh my access" }).ClickAsync();
            await access.GetByRole(AriaRole.Alert).WaitForAsync();
            Assert.Equal(0, await access.Locator("dl").CountAsync());
            SetReaderScope(test, "*");
            await access.GetByRole(AriaRole.Button, new() { Name = "Check my access" }).ClickAsync();
            await access.GetByText("My access • Read").WaitForAsync();
            await access.GetByRole(AriaRole.Button, new() { Name = "Hide details" }).ClickAsync();
            await access.Locator("dl").First.WaitForAsync(new() { State = WaitForSelectorState.Detached });

            await page.GotoAsync(Shell("test") + AppDetails + "deployment");
            await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");
            await image.WaitForAsync();

            // The first two tabs share a Test ticket. Production has an independent
            // ticket for the same subject from the previous switch.
            var editor = await context.NewPageAsync();
            await editor.GotoAsync(Shell("test") + "/resources/add?type=cloudshell.network");
            var picker = editor.Locator(".environment-switcher fluent-button").First;
            await picker.WaitForAsync();
            var name = editor.Locator("#network-resource-id input");
            await name.FillAsync("revoked-draft");
            await name.BlurAsync();
            await picker.ClickAsync();
            await editor.Locator("fluent-menu-item:visible").Filter(new() { HasText = "Team production" }).ClickAsync();
            var discard = editor.GetByRole(AriaRole.Button, new() { Name = "Discard and switch" });
            await discard.WaitForAsync();

            var independent = await context.NewPageAsync();
            await independent.GotoAsync(Shell("production") + AppDetails + "deployment");
            var productionImage = independent.GetByText("example/api:production", new() { Exact = true });
            await productionImage.WaitForAsync();
            await independent.Locator(".environment-switcher").WaitForAsync();
            var logout = await context.NewPageAsync();
            await logout.GotoAsync(Shell("test") + "/account/logout");
            await logout.Locator("fluent-button[type=submit]").ClickAsync();
            await denied.WaitForAsync();
            Assert.Equal(0, await image.CountAsync());
            Assert.Equal(0, await toggle.CountAsync());
            await editor.GetByRole(AriaRole.Heading, new() { Name = "Access denied" }).WaitForAsync();
            Assert.Equal(0, await discard.CountAsync());
            Assert.Equal(0, await name.CountAsync());
            Assert.Equal("test.localhost", new Uri(editor.Url).Host);
            await independent.Locator(".environment-switcher fluent-button").First.ClickAsync();
            await independent.Locator("fluent-menu-item:visible").Filter(new() { HasText = "Team test" }).WaitForAsync();
            await independent.ReloadAsync();
            await productionImage.WaitForAsync();
            await independent.Locator(".environment-switcher").WaitForAsync();
            Assert.Equal("production.localhost", new Uri(independent.Url).Host);
        }, builder =>
        {
            builder.Services.AddSingleton<CircuitHandler>(connections);
            builder.WebHost.ConfigureKestrel(options =>
                options.Listen(IPAddress.Loopback, browserPort.Value, listener => listener.UseHttps(certificate)));
        }, deployment);
    }

    private async Task VerifySwitchAsync(IPage page, Destinations routes, WebApplication production)
    {
        await page.GotoAsync(Shell("test") + "/resources/add?type=cloudshell.network");
        var picker = page.Locator(".environment-switcher fluent-button").First;
        await picker.WaitForAsync();
        var name = page.Locator("#network-resource-id input");
        await name.FillAsync("only-in-test");
        await name.BlurAsync();
        async Task SelectProduction()
        {
            await picker.ClickAsync();
            await page.Locator("fluent-menu-item:visible").Filter(new() { HasText = "Team production" }).ClickAsync();
        }

        routes.RejectProductionProbe = true;
        await SelectProduction();
        await page.Locator(".environment-switcher [role=alert]").WaitForAsync();
        Assert.Equal("only-in-test", await name.InputValueAsync());
        routes.RejectProductionProbe = false;

        await SelectProduction();
        var stay = page.GetByRole(AriaRole.Button, new() { Name = "Stay on this page" });
        await stay.WaitForAsync();
        Assert.Equal(0, await page.GetByText("Keep draft and leave").CountAsync());
        await stay.ClickAsync();
        await stay.WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        Assert.Equal("only-in-test", await name.InputValueAsync());
        Assert.Equal("test.localhost", new Uri(page.Url).Host);

        await page.SetViewportSizeAsync(390, 844);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await SelectProduction();
        await page.GetByRole(AriaRole.Button, new() { Name = "Discard and switch" }).ClickAsync();
        await page.WaitForURLAsync(Shell("production") + "/resources**");
        await page.Locator("#resource-inventory").WaitForAsync();
        Assert.Equal("/resources", new Uri(page.Url).AbsolutePath);
        await page.SetViewportSizeAsync(1280, 800);
        await page.GotoAsync(Shell("production") + "/resources/cloudshell.network%3Aorders/details?tab=general%3Aoverview");
        await picker.WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Check my access" }).ClickAsync();
        var inspection = page.Locator(".principal-inspection");
        var identifier = inspection.Locator("#access-principal-id input");
        var inspect = inspection.GetByRole(AriaRole.Button, new() { Name = "Inspect access" });
        await identifier.FillAsync("bob");
        await inspect.ClickAsync();
        await inspection.GetByText("Directory snapshot • Read").WaitForAsync();
        await inspection.GetByText("Role CloudShell.Reader grants this permission").First.WaitForAsync();
        var grant = inspection.GetByRole(AriaRole.Button, new() { Name = "Grant operator access" });
        Assert.Equal(0, await grant.CountAsync());
        const string manage = "Authentication:RolePermissions:CloudShell.Inspector:1";
        const string delegateAccess = "Authentication:RolePermissions:CloudShell.Inspector:2";
        production.Configuration[manage] = "resources.manage";
        production.Configuration[delegateAccess] = "resources.access.manage";
        ((IConfigurationRoot)production.Configuration).Reload();
        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh my access" }).ClickAsync();
        await grant.WaitForAsync();
        await identifier.FillAsync("bob");
        await grant.ClickAsync();
        var confirm = inspection.GetByRole(AriaRole.Button, new() { Name = "Confirm grant" });
        await confirm.WaitForAsync();
        await identifier.FillAsync("unknown");
        await confirm.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await identifier.FillAsync("bob");
        await grant.ClickAsync();
        await confirm.ClickAsync();
        await inspection.GetByText("Operator access granted.").WaitForAsync();
        await inspect.ClickAsync();
        await inspection.GetByText("Direct operator assignment").First.WaitForAsync();
        await inspection.GetByRole(AriaRole.Button, new() { Name = "Revoke operator access" }).ClickAsync();
        await inspection.GetByRole(AriaRole.Button, new() { Name = "Confirm revocation" }).ClickAsync();
        await inspection.GetByText("Operator assignment revoked.").WaitForAsync();
        await inspect.ClickAsync();
        await inspection.GetByText("Directory snapshot • Read").WaitForAsync();
        Assert.Equal(0, await inspection.GetByText("Direct operator assignment").CountAsync());
        var grantGroup = inspection.GetByRole(AriaRole.Button, new() { Name = "Grant group operator access" });
        Assert.Equal(0, await grantGroup.CountAsync());
        const string manageGroup = "Authentication:RolePermissions:CloudShell.Inspector:3";
        production.Configuration[manageGroup] = "resource-groups.manage";
        ((IConfigurationRoot)production.Configuration).Reload();
        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh my access" }).ClickAsync();
        await grantGroup.WaitForAsync();
        await identifier.FillAsync("bob");
        await grantGroup.ClickAsync();
        await inspection.GetByText("Grant bob operator access to all current and future members of resource group team?").WaitForAsync();
        await confirm.ClickAsync();
        await inspection.GetByText("Assignment scope • Resource group team").WaitForAsync();
        await inspect.ClickAsync();
        await inspection.GetByText("Resource group operator assignment").First.WaitForAsync();
        await inspection.GetByRole(AriaRole.Button, new() { Name = "Revoke group operator access" }).ClickAsync();
        await inspection.GetByRole(AriaRole.Button, new() { Name = "Confirm revocation" }).ClickAsync();
        await inspection.GetByText("Operator assignment revoked.").WaitForAsync();
        await inspect.ClickAsync();
        await inspection.GetByText("Directory snapshot • Read").WaitForAsync();
        Assert.Equal(0, await inspection.GetByText("Resource group operator assignment").CountAsync());
        await grant.ClickAsync();
        production.Configuration[delegateAccess] = "shell.read";
        production.Configuration[manage] = "shell.read";
        production.Configuration[manageGroup] = "shell.read";
        ((IConfigurationRoot)production.Configuration).Reload();
        await confirm.ClickAsync();
        await inspection.GetByText("Could not confirm the change.", new() { Exact = false }).WaitForAsync();
        await identifier.FillAsync("unknown");
        await inspection.Locator("dl").First.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await inspect.ClickAsync();
        var missing = inspection.GetByRole(AriaRole.Alert);
        await missing.WaitForAsync();
        var message = await missing.InnerTextAsync();
        production.Configuration[InspectorPermission] = "shell.read";
        ((IConfigurationRoot)production.Configuration).Reload();
        await identifier.FillAsync("bob");
        await missing.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await inspect.ClickAsync();
        await missing.WaitForAsync();
        Assert.Equal(message, await missing.InnerTextAsync());
        Assert.Equal(0, await inspection.Locator("dl").CountAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Refresh my access" }).ClickAsync();
        // The caller's read level is identical before and after the refresh.
        await inspection.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        await page.GetByText("My access • Read").WaitForAsync();
        Assert.Equal(0, await inspection.CountAsync());
        await page.GotoAsync(Shell("production") + AppDetails + "deployment");
        await page.GetByText("example/api:production", new() { Exact = true }).WaitForAsync();
        Assert.Equal(0, await page.GetByText("example/api:test").CountAsync());
        await picker.WaitForAsync();
        await picker.PressAsync("Enter");
        await page.Locator("fluent-menu-item:visible").Filter(new() { HasText = "Team test" }).PressAsync("Enter");
        await page.WaitForURLAsync(Shell("test") + "/resources**");
        await page.Locator("#resource-inventory").WaitForAsync();
    }

    private async Task VerifyScopedTemplateAsync(IPage page, WebApplication test)
    {
        const string create = "Authentication:RolePermissions:CloudShell.Inspector:0";
        const string manage = "Authentication:RolePermissions:CloudShell.Inspector:1";
        test.Configuration[create] = "resources.create";
        test.Configuration[manage] = "resources.manage";
        SetReaderScope(test, "team");
        try
        {
            await page.GotoAsync(Shell("test") + "/resources/templates");
            await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");
            var panel = page.Locator(".template-panel").Filter(new() { HasText = "Import group" });
            Task Apply(string name, string environment, char digest) =>
                SubmitAsync(name, environment, "scoped-orders", "registry.example.test/orders@sha256:" + new string(digest, 64));

            async Task SubmitAsync(string name, string environment, string app, string image)
            {
                var document = $$"""
                    name: {{name}}
                    environmentId: {{environment}}
                    metadata:
                      resourceGroup.id: team
                    resources:
                      - type: application.container-app
                        name: {{app}}
                        image: {{image}}
                    """;
                await panel.Locator(".monaco-editor").WaitForAsync();
                await panel.EvaluateAsync("""
                    (element, text) => {
                        const editor = monaco.editor.getEditors().find(e => element.contains(e.getDomNode()));
                        editor.setValue(text);
                    }
                    """, document);
                if (name is "Create" or "Update" or "First" or "Second")
                {
                    await panel.GetByRole(AriaRole.Button, new() { Name = "Preview changes" }).ClickAsync();
                    var plan = page.Locator(".template-diagnostics").Filter(new() { HasText = "Deployment preview" });
                    await Assertions.Expect(plan).ToContainTextAsync("application.container-app:" + app);
                    await Assertions.Expect(plan).ToContainTextAsync(name == "Create" ? "Create" : "Update");
                }
                await panel.GetByRole(AriaRole.Button, new() { Name = "Apply template" }).ClickAsync();
            }

            var status = page.Locator(".procedure-message").First;
            if (liveRollout is { } live)
            {
                var first = await live.PublishAsync("first");
                await SubmitAsync("First", "test", "orders", first);
                await Assertions.Expect(status).ToContainTextAsync("Applied template First", new() { Timeout = 120000 });
                await live.AssertServingAsync(first, "first");
                var second = await live.PublishAsync("second");
                SetReaderScope(test, "other");
                await SubmitAsync("Denied", "test", "orders", second);
                await Assertions.Expect(status).ToContainTextAsync("Template operation denied.");
                await live.AssertColdAsync(second);
                await live.AssertServingAsync(first, "first");
                SetReaderScope(test, "team");
                await SubmitAsync("Second", "test", "orders", second);
                await Assertions.Expect(status).ToContainTextAsync("Applied template Second", new() { Timeout = 120000 });
                await live.AssertServingAsync(second, "second");
                var revisions = page.Locator(".template-diagnostics").Filter(new() { HasText = "Deployment revisions" });
                await Assertions.Expect(revisions.Locator("dd").Nth(0)).ToHaveTextAsync(second);
                await Assertions.Expect(revisions.Locator("dd").Nth(1)).ToHaveTextAsync(second);
                await Assertions.Expect(revisions.Locator("dd").Nth(2)).ToHaveTextAsync("Yes");
                if (live.Staged)
                {
                    async Task RejectAsync(string broken)
                    {
                        await SubmitAsync("Broken", "test", "orders", broken);
                        await Assertions.Expect(status).ToContainTextAsync("Template committed with errors.",
                            new() { Timeout = 120000 });
                        await Assertions.Expect(revisions.Locator("dd").Nth(0)).ToHaveTextAsync(broken);
                        await Assertions.Expect(revisions.Locator("dd").Nth(1)).ToHaveTextAsync(second);
                        await Assertions.Expect(revisions.Locator("dd").Nth(2)).ToHaveTextAsync("Yes");
                    }

                    await live.AssertRollbackAsync(second, RejectAsync);
                    await page.ReloadAsync();
                    await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");
                    await live.AssertRouteRestoredAsync(second, RejectAsync);
                }

                await page.GotoAsync(Shell("test") + "/health");
                await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");
                await page.GetByRole(AriaRole.Button, new() { Name = "Refresh", Exact = true }).ClickAsync();
                var orders = page.Locator(".health-resource").Filter(new()
                {
                    Has = page.Locator("fluent-anchor[href*='application.container-app'][href*='orders']")
                });
                await orders.Locator(".health-resource-heading").GetByText("Healthy", new() { Exact = true })
                    .WaitForAsync();
                return;
            }

            await Apply("Wrong", "production", 'c');
            await Assertions.Expect(status).ToContainTextAsync("Template operation denied.");
            await Apply("Create", "test", 'a');
            await Assertions.Expect(status).ToContainTextAsync("Applied template Create");
            SetReaderScope(test, "other");
            await Apply("Denied", "test", 'c');
            await Assertions.Expect(status).ToContainTextAsync("Template operation denied.");
            SetReaderScope(test, "team");
            await Apply("Update", "test", 'b');
            await Assertions.Expect(status).ToContainTextAsync("Applied template Update");
            var runtime = Assert.IsType<DeploymentTestRuntime>(test.Services.GetRequiredService<
                CloudShell.ControlPlane.Providers.IContainerApplicationRuntimeHandler>());
            Assert.Contains(("application.container-app:scoped-orders",
                "registry.example.test/orders@sha256:" + new string('b', 64)), runtime.Images);
            Assert.DoesNotContain(runtime.Images, entry => entry.Image?.EndsWith(new string('c', 64)) == true);
            var graph = test.Services.GetRequiredService<CloudShell.ResourceModel.ResourceGraphModel>();
            var state = Assert.Single(graph.GetSnapshot().Resources, r => r.Name == "scoped-orders");
            Assert.Equal("registry.example.test/orders@sha256:" + new string('b', 64),
                state.ResourceAttributes["container.image"].ToString());
        }
        finally
        {
            test.Configuration[create] = null;
            test.Configuration[manage] = null;
            SetReaderScope(test, "*");
        }
    }

    private async Task VerifyRegistrationGuardAsync(IPage page)
    {
        ILocator Button(string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        await page.GotoAsync(Shell("test") + "/resources/add?type=cloudshell.network");
        await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");
        var name = page.Locator("#network-resource-id input");
        await name.FillAsync("team-draft");
        await name.BlurAsync();
        await Button("Resource types").ClickAsync();
        await Button("Stay on this page").ClickAsync();
        await Button("Stay on this page").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        Assert.Equal("team-draft", await name.InputValueAsync());

        await Button("Resource types").ClickAsync();
        await Button("Keep draft and leave").ClickAsync();
        var configure = page.Locator("fluent-anchor[href*='type=cloudshell.network']:visible").First;
        await configure.ClickAsync();
        await page.Locator(".draft-notice").WaitForAsync();
        Assert.Equal("team-draft", await name.InputValueAsync());

        await Button("Resource types").ClickAsync();
        await Button("Leave without saving").ClickAsync();
        await configure.ClickAsync();
        await name.WaitForAsync();
        Assert.Equal("", await name.InputValueAsync());
        Assert.Equal(0, await page.Locator(".draft-notice").CountAsync());
    }

    private async Task VerifyGroupGuardAsync(IPage page)
    {
        ILocator Button(string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
        await page.GotoAsync(Shell("test") + "/resources/groups/new");
        await page.WaitForSelectorAsync("#navmenu-toggle.collapsed");
        var name = page.Locator("#group-name input");
        await name.FillAsync("team-project");
        await Button("Cancel").ClickAsync();
        await Button("Stay on this page").WaitForAsync();
        Assert.Equal(0, await Button("Keep draft and leave").CountAsync());
        await Button("Stay on this page").PressAsync("Escape");
        await Button("Stay on this page").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        Assert.Equal("team-project", await name.InputValueAsync());
        await Button("Cancel").ClickAsync();
        await Button("Leave without saving").ClickAsync();
        await Button("Stay on this page").WaitForAsync(new() { State = WaitForSelectorState.Hidden });
        await page.Locator("#resource-inventory").WaitForAsync();
        Assert.Equal("/resources", new Uri(page.Url).AbsolutePath);
    }

    private sealed class ConnectionTracker : CircuitHandler
    {
        public Channel<Circuit> Circuits { get; } = Channel.CreateUnbounded<Circuit>();
        public Channel<HttpContext> Sockets { get; } = Channel.CreateUnbounded<HttpContext>();

        public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken) =>
            Circuits.Writer.WriteAsync(circuit, cancellationToken).AsTask();
    }
}

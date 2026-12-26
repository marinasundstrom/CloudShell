using Microsoft.Playwright;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using static CloudShell.Sample.Tests.LiveKeycloakIdentitySetupTests;

namespace CloudShell.Sample.Tests;

[Collection(SampleSmokeCollection.Name)]
public sealed class TenantProviderBrowserTests
{
    [Fact, Trait("Category", "Integration"), Trait("Category", "DockerIntegration"), Trait("Category", "BrowserIntegration")]
    public async Task KeycloakMigratesTenantAccountsAndRetiresTheOriginalEnrollmentProvider()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(14));
        var ct = timeout.Token;
        var name = "cloudshell-enrollment-" + Guid.NewGuid().ToString("N");
        var directory = Directory.CreateTempSubdirectory();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var origin = $"https://{listener.LocalEndpoint}";
        var secret = Guid.NewGuid().ToString("N");
        var password = Guid.NewGuid().ToString("N") + "!aB7";
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var cert = Path.Combine(directory.FullName, "host.pfx");
        await File.WriteAllBytesAsync(cert, certificate.Export(X509ContentType.Pfx, secret), ct);
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var host = Path.GetFullPath(Path.Combine(output.FullName, "../../../../CloudShell.Host/bin",
            output.Parent!.Name, output.Name, "CloudShell.Host.dll"));
        var server = new Process
        {
            StartInfo = new("dotnet")
            {
                WorkingDirectory = directory.FullName, UseShellExecute = false, ArgumentList = { host },
                RedirectStandardOutput = true, RedirectStandardError = true
            }
        };
        var started = false;
        try
        {
            await Docker(ct, "run", "-d", "--name", name, "-p", "127.0.0.1::8080",
                "-e", "KC_BOOTSTRAP_ADMIN_USERNAME=admin", "-e", "KC_BOOTSTRAP_ADMIN_PASSWORD=" + password,
                "quay.io/keycloak/keycloak:26.2", "start-dev");
            var port = (await Docker(ct, "port", name, "8080/tcp")).Trim().Split(':')[^1];
            using var admin = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:" + port) };
            await SetupProviderAsync(admin, origin, password, secret, ct);
            var env = server.StartInfo.Environment;
            foreach (var k in env.Keys.ToArray())
                if (k.StartsWith("CloudShell", StringComparison.OrdinalIgnoreCase) || k.Contains("__")) env.Remove(k);
            env["ASPNETCORE_URLS"] = origin;
            env["ASPNETCORE_ENVIRONMENT"] = "Development";
            env["Kestrel__Certificates__Default__Path"] = cert;
            env["Kestrel__Certificates__Default__Password"] = secret;
            env["CloudShell__TenantSignup__Enabled"] = "true";
            env["CloudShell__TenantSignup__Provider"] = "OpenIdConnect";
            env["CloudShell__TenantSignup__InstallationId"] = "team";
            env["CloudShell__TenantSignup__PublicOrigin"] = origin;
            env["Authentication__OpenIdConnect__Authority"] = admin.BaseAddress + "realms/team";
            env["Authentication__OpenIdConnect__RequireHttpsMetadata"] = "false";
            env["Authentication__OpenIdConnect__ClientId"] = "portal";
            env["Authentication__OpenIdConnect__ClientSecret"] = secret;
            env["Authentication__LinkedOpenIdConnect__Enabled"] = "true";
            env["Authentication__LinkedOpenIdConnect__AllowMigration"] = "true";
            env["Authentication__LinkedOpenIdConnect__Authority"] = admin.BaseAddress + "realms/alternate";
            env["Authentication__LinkedOpenIdConnect__RequireHttpsMetadata"] = "false";
            env["Authentication__LinkedOpenIdConnect__ClientId"] = "secondary";
            env["Authentication__LinkedOpenIdConnect__ClientSecret"] = secret;
            var signup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.OutputDataReceived += (_, e) =>
            {
                if (e.Data?.Contains("Tenant signup is open") == true) signup.TrySetResult();
                if (e.Data?.Contains("Now listening on") == true) ready.TrySetResult();
            };
            server.EnableRaisingEvents = true;
            server.Exited += (_, _) => { signup.TrySetCanceled(); ready.TrySetCanceled(); };
            listener.Stop();
            started = server.Start();
            server.BeginOutputReadLine();
            server.BeginErrorReadLine();
            await signup.Task.WaitAsync(ct);
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync();
            async Task RestartAsync()
            {
                foreach (var context in browser.Contexts.ToArray()) await context.CloseAsync();
                var startInfo = server.StartInfo;
                server.Kill(true);
                await server.WaitForExitAsync(ct);
                server.Dispose();
                started = false;
                server = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
                var listening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                server.OutputDataReceived += (_, e) =>
                {
                    if (e.Data?.Contains("Now listening on") == true) listening.TrySetResult();
                };
                server.Exited += (_, _) => listening.TrySetException(new InvalidOperationException("Tenant restart failed."));
                started = server.Start();
                server.BeginOutputReadLine();
                server.BeginErrorReadLine();
                await listening.Task.WaitAsync(ct);
            }

            async Task<IPage> Visit(string path, string user, string? credential = null, bool originalProvider = false)
            {
                var page = await browser.NewPageAsync(new() { IgnoreHTTPSErrors = true });
                page.SetDefaultTimeout(45000);
                await page.GotoAsync(origin + path);
                await page.GetByText(originalProvider ? "Sign in with the original provider" : "Continue with your identity provider").First.ClickAsync();
                await page.Locator("#username").FillAsync(user);
                await page.Locator("#password").FillAsync(credential ?? password);
                await page.Locator("#kc-login").ClickAsync();
                return page;
            }

            async Task CheckSession(IPage page)
            {
                try { await page.WaitForURLAsync(origin + "/resources**"); }
                catch (TimeoutException)
                {
                    throw new InvalidOperationException($"Portal sign-in stopped at {new Uri(page.Url).AbsolutePath}.");
                }
                var response = await page.Context.APIRequest.GetAsync(origin + "/api/control-plane/v1/whoami");
                Assert.Equal(200, response.Status);
            }

            var unverified = await Visit("/", "unverified");
            await unverified.GetByText("Sign in with a provider account that has a verified email.").WaitForAsync();
            var owner = await Visit("/", "owner");
            await owner.GetByText("owner@example.test").WaitForAsync();
            await owner.GetByText("Create tenant", new() { Exact = true }).ClickAsync();
            await ready.Task.WaitAsync(ct);
            await owner.GotoAsync(origin + "/account/login");
            await owner.GetByText("Continue with your identity provider").First.ClickAsync();
            await CheckSession(owner);
            async Task<string> Invite(IPage page, string address)
            {
                await page.GotoAsync(origin + "/tenant/invitations");
                var field = page.Locator("#invite-email input").First;
                await field.WaitForAsync();
                await field.FillAsync(address);
                await field.PressAsync("Tab");
                await page.Locator("fluent-button:not([disabled])").Filter(new() { HasText = "Create invitation" }).First.ClickAsync();
                await page.Locator("#invitation-code").Or(page.GetByText("Could not invite this address"))
                    .Or(page.GetByText("Invitation service unavailable")).First.WaitForAsync();
                Assert.True(await page.Locator("#invitation-code").IsVisibleAsync(), "Invitation creation failed.");
                return await page.Locator("#invitation-code").InnerTextAsync();
            }
            var code = await Invite(owner, "member@example.test");
            async Task Redeem(IPage page)
            {
                await page.Locator("#code input").First.FillAsync(code);
                await page.Locator("fluent-button").Filter(new() { HasText = "Accept invitation" }).First.ClickAsync();
            }
            var other = await Visit("/account/login", "other");
            await Redeem(other);
            await other.GetByText("Check the invited account").WaitForAsync();
            var member = await Visit("/account/login", "member");
            await Redeem(member);
            await CheckSession(member);
            await member.GotoAsync(origin + "/tenant");
            await member.GetByText("Console unavailable").First.WaitForAsync();
            var returning = await Visit("/account/login", "member");
            await CheckSession(returning);
            await owner.GotoAsync(origin + "/tenant");
            await owner.GetByText("member@example.test", new() { Exact = true }).First.WaitForAsync();
            await owner.GetByText("OpenID Connect", new() { Exact = true }).First.WaitForAsync();
            await owner.Locator("fluent-button:not([disabled])").Filter(new() { HasText = "Manage access" }).First.ClickAsync();
            await owner.GetByText("Suspend access", new() { Exact = true }).First.ClickAsync();
            await owner.GetByText("Suspended", new() { Exact = true }).First.WaitForAsync();
            var denied = await Visit("/account/login", "member");
            await denied.GetByText("Sign-in failed. Check your account and tenant access.").WaitForAsync();

            await owner.Locator("fluent-button:not([disabled])").Filter(new() { HasText = "Manage access" }).First.ClickAsync();
            await owner.GetByText("Assign Contributor", new() { Exact = true }).First.ClickAsync();
            await owner.GetByText("CloudShell.Contributor", new() { Exact = true }).First.WaitForAsync();
            var active = await Visit("/account/login", "member");
            await CheckSession(active);
            var parallel = await Visit("/account/login", "owner");
            await CheckSession(parallel);
            await owner.GetByText("Manage ownership", new() { Exact = true }).First.ClickAsync();
            await owner.Locator("#member input").First.FillAsync("member@example.test");
            await owner.GetByText("Verify with your identity provider").First.ClickAsync();
            // The existing Keycloak SSO session must still prompt for credentials.
            await owner.Locator("#password").WaitForAsync();
            if (await owner.Locator("#username").IsVisibleAsync() && await owner.Locator("#username").IsEditableAsync())
                await owner.Locator("#username").FillAsync("owner");
            await owner.Locator("#password").FillAsync(password);
            await owner.Locator("#kc-login").ClickAsync();
            var confirm = owner.GetByText("Confirm transfer", new() { Exact = true }).First;
            await confirm.Or(owner.GetByText("Transfer failed.")).First.WaitForAsync();
            Assert.True(await confirm.IsVisibleAsync(), "Provider verification failed.");
            await owner.GetByText("member@example.test", new() { Exact = true }).First.WaitForAsync();
            await parallel.GotoAsync(origin + "/account/ownership");
            await parallel.GetByText("Verify with your identity provider").First.WaitForAsync();
            Assert.Equal(0, await parallel.GetByText("Confirm transfer").CountAsync());
            await confirm.ClickAsync();
            await owner.GetByText("Ownership transferred.").First.WaitForAsync();
            foreach (var stale in new[] { active, parallel })
            {
                var response = await stale.Context.APIRequest.GetAsync(origin + "/api/control-plane/v1/whoami",
                    new() { MaxRedirects = 0 });
                Assert.Contains(response.Status, new[] { 401, 403, 302 });
            }
            var former = await Visit("/account/login", "owner");
            await CheckSession(former);
            await former.GotoAsync(origin + "/tenant");
            await former.GetByText("Console unavailable").First.WaitForAsync();
            var successor = await Visit("/account/login", "member");
            await CheckSession(successor);
            await successor.GotoAsync(origin + "/account/ownership");
            await successor.GetByText("Verify with your identity provider").First.WaitForAsync();

            async Task<IPage> Recover(string user, string credential)
            {
                var page = await browser.NewPageAsync(new() { IgnoreHTTPSErrors = true });
                page.SetDefaultTimeout(45000);
                await page.GotoAsync(origin + "/account/login");
                await page.GetByText("Recover tenant owner account").First.ClickAsync();
                await page.GetByText("Verify owner with your identity provider").First.ClickAsync();
                await page.Locator("#username").FillAsync(user);
                await page.Locator("#password").FillAsync(credential);
                await page.Locator("#kc-login").ClickAsync();
                return page;
            }

            var rejected = await Recover("owner", password);
            await rejected.GetByText("Owner recovery failed.").First.WaitForAsync();
            var who = origin + "/api/control-plane/v1/whoami";
            Assert.Equal(200, (await successor.Context.APIRequest.GetAsync(who)).Status);
            Assert.Contains((await rejected.Context.APIRequest.GetAsync(who, new() { MaxRedirects = 0 })).Status,
                new[] { 401, 403, 302 });

            // Simulate provider support issuing a temporary credential. Only the test controls Keycloak.
            await AuthenticateAdminAsync(admin, password, ct);
            var results = await admin.GetFromJsonAsync<JsonElement>("/admin/realms/team/users?username=member&exact=true", ct);
            var subject = results.EnumerateArray().Single().GetProperty("id").GetString();
            var temporary = Guid.NewGuid().ToString("N") + "!aB7";
            using var reset = await admin.PutAsJsonAsync($"/admin/realms/team/users/{subject}/reset-password",
                new { type = "password", value = temporary, temporary = true }, ct);
            reset.EnsureSuccessStatusCode();
            var recovering = await Recover("member", temporary);
            var replacement = Guid.NewGuid().ToString("N") + "!aB7";
            await recovering.Locator("#password-new").FillAsync(replacement);
            await recovering.Locator("#password-confirm").FillAsync(replacement);
            await recovering.Locator("form button[type=submit], form input[type=submit]").First.ClickAsync();
            await recovering.GetByText("Owner recovery complete.").First.WaitForAsync();
            foreach (var page in new[] { successor, recovering })
                Assert.Contains((await page.Context.APIRequest.GetAsync(who, new() { MaxRedirects = 0 })).Status,
                    new[] { 401, 403, 302 });
            Assert.Equal(200, (await former.Context.APIRequest.GetAsync(who)).Status);
            var restored = await Visit("/account/login", "member", replacement);
            await CheckSession(restored);
            await restored.GotoAsync(origin + "/account/ownership");
            await restored.GetByText("Verify with your identity provider").First.WaitForAsync();

            async Task Authenticate(IPage page, string realm, string username, string credential)
            {
                await page.WaitForURLAsync($"**/realms/{realm}/**");
                await page.Locator("#password").WaitForAsync();
                var field = page.Locator("#username");
                if (await field.IsVisibleAsync() && await field.IsEditableAsync()) await field.FillAsync(username);
                await page.Locator("#password").FillAsync(credential);
                await page.Locator("#kc-login").ClickAsync();
            }

            async Task<IPage> LinkedLogin(string username = "alternate")
            {
                var page = await browser.NewPageAsync(new() { IgnoreHTTPSErrors = true });
                page.SetDefaultTimeout(45000);
                await page.GotoAsync(origin + "/account/login");
                await page.GetByText("Sign in with a linked account").First.ClickAsync();
                await Authenticate(page, "alternate", username, password);
                return page;
            }

            // Same verified email in the second realm must never bind an existing account automatically.
            var unlinked = await LinkedLogin();
            await unlinked.GetByText("Sign-in failed.").First.WaitForAsync();
            var methods = origin + "/account/sign-in-methods";
            async Task Link(IPage page, string user, string credential)
            {
                await page.GotoAsync(methods);
                await page.GetByText("Link another account").First.ClickAsync();
                await Authenticate(page, "team", user, credential);
                await Authenticate(page, "alternate", "alternate", password);
                await page.GetByText("member@example.test", new() { Exact = true }).First.WaitForAsync();
                await page.GetByText("Confirm link").First.ClickAsync();
            }

            await Link(restored, "member", replacement);
            await restored.GetByText("Sign-in methods updated.").First.WaitForAsync();
            var linked = await LinkedLogin();
            await CheckSession(linked);
            await linked.GotoAsync(origin + "/account/ownership");
            await linked.GetByText("Verify with your identity provider").First.WaitForAsync();
            // The same subject cannot be claimed by the previous owner, now a Reader.
            await Link(former, "owner", password);
            await former.GetByText("Unable to change sign-in methods.").First.WaitForAsync();
            var original = await Visit("/account/login", "member", replacement);
            await CheckSession(original);
            await linked.GotoAsync(methods);
            await linked.GetByText("Remove linked account").First.ClickAsync();
            await Authenticate(linked, "team", "member", replacement);
            await linked.GetByText("Confirm removal").First.ClickAsync();
            await linked.GetByText("Sign-in methods updated.").First.WaitForAsync();
            Assert.Contains((await original.Context.APIRequest.GetAsync(who, new() { MaxRedirects = 0 })).Status,
                new[] { 401, 403, 302 });
            var removed = await LinkedLogin();
            await removed.GetByText("Sign-in failed.").First.WaitForAsync();
            foreach (var context in browser.Contexts.ToArray()) await context.CloseAsync();
            var relink = await Visit("/account/login", "member", replacement);
            await CheckSession(relink);
            await Link(relink, "member", replacement);
            await relink.GetByText("Sign-in methods updated.").First.WaitForAsync();

            async Task<IPage> Migrate(string source, string credential, string target, bool switched = false)
            {
                var old = await Visit("/account/login", source, credential, originalProvider: switched);
                await CheckSession(old);
                var identity = await (await old.Context.APIRequest.GetAsync(who)).TextAsync();
                var migrating = await Visit("/account/login", source, credential, originalProvider: switched);
                await CheckSession(migrating);
                await migrating.GotoAsync(methods);
                await migrating.GetByText("Migrate account", new() { Exact = true }).First.ClickAsync();
                await Authenticate(migrating, "team", source, credential);
                await Authenticate(migrating, "alternate", target, password);
                await migrating.GetByText("Confirm migration").First.WaitForAsync();
                Assert.Equal(200, (await old.Context.APIRequest.GetAsync(who)).Status);
                await migrating.GetByText("Confirm migration").First.ClickAsync();
                await migrating.GetByText("Migration complete.").First.WaitForAsync();
                Assert.Contains((await old.Context.APIRequest.GetAsync(who, new() { MaxRedirects = 0 })).Status,
                    new[] { 401, 403, 302 });
                var retired = await Visit("/account/login", source, credential, originalProvider: switched);
                if (switched) await retired.GetByText("Sign-in failed.").First.WaitForAsync();
                else await retired.Locator("#code input").First.WaitForAsync();
                Assert.Contains((await retired.Context.APIRequest.GetAsync(who, new() { MaxRedirects = 0 })).Status,
                    new[] { 401, 403, 302 });
                await old.Context.CloseAsync();
                await migrating.Context.CloseAsync();
                await retired.Context.CloseAsync();
                var current = switched ? await Visit("/account/login", target) : await LinkedLogin(target);
                await CheckSession(current);
                Assert.True(identity == await (await current.Context.APIRequest.GetAsync(who)).TextAsync(),
                    "Migration changed the tenant caller identity.");
                await current.GotoAsync(methods);
                await current.GetByText("Current identity provider").First.WaitForAsync();
                Assert.Equal(0, await current.GetByText("Remove linked account").CountAsync());
                return current;
            }

            var migratedOwner = await Migrate("member", replacement, "alternate");
            await migratedOwner.GotoAsync(origin + "/tenant");
            await migratedOwner.GetByText("Manage ownership").First.WaitForAsync();

            // The invitation predates the switch. Only the destination realm may redeem it.
            code = await Invite(migratedOwner, "join@example.test");
            env["CloudShell__TenantSignup__Enabled"] = "false";
            env["Authentication__LinkedOpenIdConnect__UseForEnrollment"] = "true";
            await RestartAsync();
            var wrongRealm = await Visit("/account/login", "join", originalProvider: true);
            await wrongRealm.GetByText("Sign-in failed.").First.WaitForAsync();
            var joined = await Visit("/account/login", "join");
            await Redeem(joined);
            await CheckSession(joined);
            var activeOwner = await Visit("/account/login", "alternate");
            await CheckSession(activeOwner);
            async Task Remaining(int expected)
            {
                await activeOwner.GotoAsync(origin + "/tenant/invitations");
                var count = activeOwner.Locator("#remaining-migrations").First;
                await count.WaitForAsync();
                Assert.Equal(expected.ToString(), await count.InnerTextAsync());
            }
            await Remaining(1);
            var migratedReader = await Migrate("owner", password, "reader", switched: true);
            await migratedReader.GotoAsync(origin + "/tenant");
            await migratedReader.GetByText("Console unavailable").First.WaitForAsync();
            await Remaining(0);

            env.Remove("Authentication__LinkedOpenIdConnect__UseForEnrollment");
            env["Authentication__LinkedOpenIdConnect__RetireOriginal"] = "true";
            await RestartAsync();
            var retiredLogin = await browser.NewPageAsync(new() { IgnoreHTTPSErrors = true });
            await retiredLogin.GotoAsync(origin + "/account/login");
            Assert.Equal(0, await retiredLogin.GetByText("Sign in with the original provider").CountAsync());
            var probe = await retiredLogin.Context.APIRequest.GetAsync(origin + "/account/original-provider",
                new() { MaxRedirects = 0 });
            Assert.False(probe.Headers.TryGetValue("location", out var redirect) && redirect.Contains("/realms/team"));

            // This realm exists only inside this test's disposable Keycloak container.
            await AuthenticateAdminAsync(admin, password, ct);
            using var deleted = await admin.DeleteAsync("/admin/realms/team", ct);
            deleted.EnsureSuccessStatusCode();
            env.Remove("Authentication__LinkedOpenIdConnect__RetireOriginal");
            foreach (var keyName in env.Keys.Where(k => k.StartsWith("Authentication__OpenIdConnect__")).ToArray())
                env.Remove(keyName);
            await RestartAsync();
            migratedOwner = await Visit("/account/login", "alternate");
            await CheckSession(migratedOwner);
            migratedReader = await Visit("/account/login", "reader");
            await CheckSession(migratedReader);
            await CheckSession(await Visit("/account/login", "join"));
            code = await Invite(migratedOwner, "later@example.test");
            await migratedOwner.GetByText("The original provider has been retired.").First.WaitForAsync();
            var later = await Visit("/account/login", "later");
            await Redeem(later);
            await CheckSession(later);
            var recoveredOwner = await Recover("alternate", password);
            await recoveredOwner.GetByText("Owner recovery complete.").First.WaitForAsync();
            Assert.Contains((await migratedOwner.Context.APIRequest.GetAsync(who, new() { MaxRedirects = 0 })).Status,
                new[] { 401, 403, 302 });
            Assert.Equal(200, (await migratedReader.Context.APIRequest.GetAsync(who)).Status);
            var verifiedOwner = await Visit("/account/login", "alternate");
            await CheckSession(verifiedOwner);
            await verifiedOwner.GotoAsync(origin + "/account/ownership");
            await verifiedOwner.Locator("#member input").First.FillAsync("owner@example.test");
            await verifiedOwner.GetByText("Verify with your identity provider").First.ClickAsync();
            await Authenticate(verifiedOwner, "alternate", "alternate", password);
            await verifiedOwner.GetByText("Confirm transfer", new() { Exact = true }).First.WaitForAsync();
            await verifiedOwner.GetByText("Cancel", new() { Exact = true }).First.ClickAsync();
            await verifiedOwner.GetByText("Verify with your identity provider").First.WaitForAsync();
        }
        finally
        {
            if (started && !server.HasExited) { server.Kill(true); await server.WaitForExitAsync(); }
            server.Dispose();
            directory.Delete(true);
            await Docker(CancellationToken.None, "rm", "-f", name);
        }
    }

    private static async Task SetupProviderAsync(HttpClient client, string origin, string password, string secret, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                using var ready = await client.GetAsync("/realms/master/.well-known/openid-configuration", ct);
                if (ready.IsSuccessStatusCode) break;
            }
            catch (HttpRequestException) { }
            await Task.Delay(500, ct);
        }
        await AuthenticateAdminAsync(client, password, ct);
        using var realm = await client.PostAsJsonAsync("/admin/realms", new
        {
            realm = "team", enabled = true,
            clients = new[] { new { clientId = "portal", enabled = true, protocol = "openid-connect", secret,
                publicClient = false, standardFlowEnabled = true, redirectUris = new[] { origin + "/signin-tenant" } } },
            users = new[] { "owner", "member", "other", "unverified", "join" }.Select(username => new
            {
                username, enabled = true, firstName = username, lastName = "Test",
                email = username + "@example.test", emailVerified = username != "unverified",
                credentials = new[] { new { type = "password", value = password, temporary = false } }
            })
        }, ct);
        realm.EnsureSuccessStatusCode();
        using var alternate = await client.PostAsJsonAsync("/admin/realms", new
        {
            realm = "alternate", enabled = true,
            clients = new[] { new { clientId = "secondary", enabled = true, protocol = "openid-connect", secret,
                publicClient = false, standardFlowEnabled = true, redirectUris = new[] { origin + "/signin-tenant-linked" } } },
            users = new[] { "alternate", "reader", "join", "later" }.Select(username => new
            {
                username, enabled = true, firstName = "Alternate", lastName = "Test",
                email = username switch { "alternate" => "member@example.test", "reader" => "different@example.test", _ => username + "@example.test" },
                emailVerified = true,
                credentials = new[] { new { type = "password", value = password, temporary = false } }
            })
        }, ct);
        alternate.EnsureSuccessStatusCode();
    }

    private static async Task AuthenticateAdminAsync(HttpClient client, string password, CancellationToken ct)
    {
        client.DefaultRequestHeaders.Authorization = null;
        using var response = await client.PostAsync("/realms/master/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            { ["grant_type"] = "password", ["client_id"] = "admin-cli", ["username"] = "admin", ["password"] = password }), ct);
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace CloudShell.Sample.Tests;

[Collection(SampleSmokeCollection.Name)]
public class TenantSignupTests
{
    [Fact, Trait("Category", "Integration")]
    public async Task FreshHostRequiresEmailProofAndClosesSignupAfterProvisioning()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        using var smtp = new TcpListener(IPAddress.Loopback, 0);
        smtp.Start();
        using var port = new TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var origin = $"http://{port.LocalEndpoint}";
        port.Stop();
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var host = Path.GetFullPath(Path.Combine(output.FullName, "../../../../CloudShell.Host/bin",
            output.Parent!.Name, output.Name, "CloudShell.Host.dll"));
        var directory = Directory.CreateTempSubdirectory();
        using var process = new Process
        {
            StartInfo = new("dotnet")
            {
                WorkingDirectory = directory.FullName, UseShellExecute = false,
                RedirectStandardOutput = true, ArgumentList = { host }
            }
        };
        var env = process.StartInfo.Environment;
        foreach (var key in env.Keys.ToArray())
            if (key.StartsWith("CloudShell", StringComparison.OrdinalIgnoreCase) || key.Contains("__")) env.Remove(key);
        env["ASPNETCORE_URLS"] = origin;
        const string prefix = "CloudShell__TenantSignup__";
        env[prefix + "Enabled"] = "true";
        env[prefix + "InstallationId"] = "team";
        env[prefix + "PublicOrigin"] = origin;
        env[prefix + "Smtp__Host"] = "127.0.0.1";
        env[prefix + "Smtp__Port"] = ((IPEndPoint)smtp.LocalEndpoint).Port.ToString();
        env[prefix + "Smtp__From"] = "signup@example.test";
        process.Start();
        try
        {
            Assert.Contains("Tenant signup is open", await process.StandardOutput.ReadLineAsync(token));
            using var client = new HttpClient { BaseAddress = new Uri(origin) };
            const string signup = "/account/signup";
            const string email = "owner@example.test";
            var marker = Path.Combine(directory.FullName, ".cloudshell", "installation", "installation.json");
            var request = new Dictionary<string, string> { ["action"] = "send", ["email"] = email };
            using var denied = await client.PostAsync(signup, new FormUrlEncodedContent(request), token);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            client.DefaultRequestHeaders.Add("Origin", "https://other.invalid");
            using var foreign = await client.PostAsync(signup, new FormUrlEncodedContent(request), token);
            Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
            client.DefaultRequestHeaders.Remove("Origin");
            client.DefaultRequestHeaders.Add("Origin", origin);
            var delivery = ReceiveCodeAsync(smtp, token);
            using var sent = await client.PostAsync(signup, new FormUrlEncodedContent(request), token);
            var html = await sent.Content.ReadAsStringAsync(token);
            var code = await delivery;
            Assert.False(html.Contains(code, StringComparison.Ordinal), "Signup exposed the verification code.");
            Assert.False(File.Exists(marker));
            var challenge = html.Split("name=\"challenge\" value=\"")[1].Split('"')[0];
            var password = Guid.NewGuid().ToString("N") + "!aB7";
            var verify = new Dictionary<string, string>
            {
                ["action"] = "verify", ["challenge"] = challenge, ["code"] = code,
                ["password"] = password, ["confirm"] = "mismatch"
            };
            using var invalid = await client.PostAsync(signup, new FormUrlEncodedContent(verify), token);
            var retry = await invalid.Content.ReadAsStringAsync(token);
            Assert.False(retry.Contains(password) || retry.Contains(code) || File.Exists(marker));
            verify["confirm"] = password;
            using var response = await client.PostAsync(signup, new FormUrlEncodedContent(verify), token);
            Assert.Contains("Welcome to CloudShell", await response.Content.ReadAsStringAsync(token));
            var assignment = await File.ReadAllTextAsync(marker, token);
            Assert.False(assignment.Contains(code) || assignment.Contains(password) || assignment.Contains(email));
            while (await process.StandardOutput.ReadLineAsync(token) is { } line)
            {
                if (!line.Contains("Now listening on")) continue;
                using var closed = await client.GetAsync(signup, token);
                Assert.DoesNotContain("Send verification code", await closed.Content.ReadAsStringAsync(token));
                await VerifyOwnerRecoveryAsync(origin, email, password, token);
                return;
            }
            Assert.Fail("CloudShell did not start.");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            directory.Delete(true);
        }
    }

    private static async Task VerifyOwnerRecoveryAsync(string origin, string email, string password, CancellationToken token)
    {
        using var owner = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(origin) };
        using var visitor = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(origin) };
        async Task<HttpResponseMessage> Post(HttpClient client, string path, string handler, Dictionary<string, string> fields)
        {
            var form = await client.GetStringAsync(path, token);
            fields["_handler"] = handler;
            fields["__RequestVerificationToken"] = form.Split("name=\"__RequestVerificationToken\" value=\"")[1].Split('"')[0];
            return await client.PostAsync(path, new FormUrlEncodedContent(fields), token);
        }

        using var login = await Post(owner, "/account/login", "login",
            new() { ["Input.Identifier"] = email, ["Input.Credential"] = password });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        using var issue = await Post(owner, "/account/ownership", "issue", new() { ["Issue.Password"] = password });
        Assert.True(issue.Headers.CacheControl?.NoStore);
        var html = await issue.Content.ReadAsStringAsync(token);
        var code = Regex.Match(html, @"id=""owner-code""[^>]*>([A-F0-9]{64})<").Groups[1].Value;
        Assert.Equal(64, code.Length);
        Assert.False(html.Contains(password, StringComparison.Ordinal), "Password reflected by ownership form.");
        var replacement = Guid.NewGuid().ToString("N") + "!aB7";
        Task<HttpResponseMessage> Recover() => Post(visitor, "/account/owner-recovery", "owner-recovery", new()
        {
            ["Input.Email"] = email, ["Input.Code"] = code,
            ["Input.Password"] = replacement, ["Input.Confirm"] = replacement
        });
        using var reset = await Recover();
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        using var replay = await Recover();
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var failure = await replay.Content.ReadAsStringAsync(token);
        Assert.False(failure.Contains(code) || failure.Contains(replacement));
        using var oldSession = await owner.GetAsync("/api/control-plane/v1/whoami", token);
        Assert.False(oldSession.IsSuccessStatusCode);
    }

    private static async Task<string> ReceiveCodeAsync(TcpListener smtp, CancellationToken token)
    {
        using var client = await smtp.AcceptTcpClientAsync(token);
        using var input = new StreamReader(client.GetStream());
        using var output = new StreamWriter(client.GetStream()) { AutoFlush = true, NewLine = "\r\n" };
        await output.WriteLineAsync("220 localhost");
        var data = false;
        string? code = null;
        while (await input.ReadLineAsync(token) is { } line)
        {
            if (data && line != ".")
            {
                if (Regex.IsMatch(line, "^[A-F0-9]{32}$")) code = line;
                continue;
            }
            data = line == "DATA";
            await output.WriteLineAsync(data ? "354 Send" : line == "QUIT" ? "221 Bye" : "250 OK");
            if (line == "QUIT") break;
        }
        return code ?? throw new InvalidOperationException("No verification code delivered.");
    }
}

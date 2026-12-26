using System.Diagnostics;
using System.Net;

namespace CloudShell.Sample.Tests;

[Collection(SampleSmokeCollection.Name)]
public class GuidedInstallationTests
{
    [Fact, Trait("Category", "Integration")]
    public async Task OnlyPairedSessionCanProvisionStandaloneEnvironment()
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var host = Path.GetFullPath(Path.Combine(output.FullName, "../../../../CloudShell.Host/bin",
            output.Parent!.Name, output.Name, "CloudShell.Host.dll"));
        var directory = Directory.CreateTempSubdirectory();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var token = timeout.Token;
        using var process = new Process
        {
            StartInfo = new("dotnet")
            {
                WorkingDirectory = directory.FullName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                ArgumentList = { host, "--setup" }
            }
        };
        foreach (var key in process.StartInfo.Environment.Keys.ToArray())
            if (key.StartsWith("CloudShell", StringComparison.OrdinalIgnoreCase) || key.Contains("__"))
                process.StartInfo.Environment.Remove(key);

        process.Start();
        try
        {
            var address = (await process.StandardOutput.ReadLineAsync(token))!.Split(' ')[1];
            Assert.StartsWith("http://127.0.0.1:", address);
            var path = (await process.StandardOutput.ReadLineAsync(token))!["Read the one-time setup code from ".Length..];
            var code = (await File.ReadAllTextAsync(path, token)).Trim();
            using var client = new HttpClient { BaseAddress = new Uri(address) };
            async Task<HttpResponseMessage> Post(Dictionary<string, string> fields)
            {
                using var content = new FormUrlEncodedContent(fields);
                return await client.PostAsync("/", content, token);
            }

            client.DefaultRequestHeaders.Add("Origin", "https://other.invalid");
            using var foreign = await Post(new() { ["action"] = "unlock", ["code"] = code });
            Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
            client.DefaultRequestHeaders.Remove("Origin");
            using var unlock = await Post(new() { ["action"] = "unlock", ["code"] = code });
            Assert.False(File.Exists(path));
            var session = (await unlock.Content.ReadAsStringAsync(token)).Split("name=\"session\" value=\"")[1].Split('"')[0];
            using var replay = await Post(new() { ["action"] = "unlock", ["code"] = code });
            Assert.Equal(HttpStatusCode.Forbidden, replay.StatusCode);
            using var review = await Post(new()
            {
                ["action"] = "review", ["session"] = session, ["installation"] = "team", ["environment"] = "test"
            });
            review.EnsureSuccessStatusCode();
            var password = Guid.NewGuid().ToString("N") + "!aB7";
            using var install = await Post(new()
            {
                ["action"] = "install", ["session"] = session, ["email"] = "owner@example.org",
                ["password"] = password, ["confirm"] = password
            });
            var result = await install.Content.ReadAsStringAsync(token);
            Assert.True(result.Contains("Start CloudShell") && !result.Contains(password));
            var marker = Path.Combine(directory.FullName, ".cloudshell", "installation", "installation.json");
            var assignment = await File.ReadAllTextAsync(marker, token);
            Assert.False(assignment.Contains(password, StringComparison.Ordinal));
            using var json = System.Text.Json.JsonDocument.Parse(assignment);
            var plan = json.RootElement.GetProperty("Plan");
            Assert.Equal("test", plan.GetProperty("EnvironmentId").GetString());
            Assert.Null(plan.GetProperty("TenantId").GetString());
            Assert.False(plan.GetProperty("EnableCliLogin").GetBoolean());
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            directory.Delete(true);
        }
    }
}

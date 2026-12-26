using System.Diagnostics;
using System.Text.Json;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task CliTransfersBinaryFilesWithoutOverwritingExistingDestinations()
    {
        using var http = await StartAsync();
        Authorize(http);
        var bin = new DirectoryInfo(AppContext.BaseDirectory);
        var cli = System.IO.Path.Combine(bin.Parent!.Parent!.Parent!.Parent!.FullName,
            "CloudShell.Cli", "bin", bin.Parent.Name, bin.Name, "cloudshell.dll");
        Assert.True(File.Exists(cli), "Build the solution before exercising the CLI.");
        var file = System.IO.Path.Combine(root.FullName, "upload.bin");
        var copy = file + ".copy";
        var bytes = new byte[] { 0, 1, 2, 255 };
        await File.WriteAllBytesAsync(file, bytes);
        const string key = "data/June #1";
        using var uploaded = JsonDocument.Parse(await Run(0, "upload", "orders", key, file));
        var tag = uploaded.RootElement.GetProperty("eTag").GetString()!;
        await Run(1, "upload", "orders", key, file);
        Assert.Contains(key, await Run(0, "list", "orders", "--prefix", "data/"));
        await Run(0, "download", "orders", key, copy);
        await Run(1, "download", "orders", key, copy);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(copy));
        Authorize(http, "read");
        await Run(1, "delete", "orders", key);
        Authorize(http);
        await Run(0, "delete", "orders", key, "--if-match", tag);
        Assert.Empty((await Run(0, "list", "orders")).Trim());

        async Task<string> Run(int expected, params string[] arguments)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                ArgumentList = { cli, "blob" }
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            start.ArgumentList.Add("--endpoint");
            start.ArgumentList.Add(http.BaseAddress!.AbsoluteUri);
            start.Environment["CLOUDSHELL_BLOB_TOKEN"] = http.DefaultRequestHeaders.Authorization!.Parameter;
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45)); }
            finally { if (!process.HasExited) process.Kill(true); }
            var output = await stdout;
            Assert.True(process.ExitCode == expected, output + await stderr);
            return output;
        }
    }
}

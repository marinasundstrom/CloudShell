using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FluentUI.AspNetCore.Components;
using Microsoft.Playwright;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests
{
    [Fact]
    [Trait("Category", "Integration")]
    [Trait("Category", "BrowserIntegration")]
    public async Task BrowserTransfersAndConditionallyDeletesFromTheBlobsPane()
    {
        using var http = await StartAsync();
        Authorize(http);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(BlobTestPage).Assembly.GetName().Name,
            EnvironmentName = "Development"
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddFluentUIComponents();
        ConfigurePane(builder.Services, http.BaseAddress!.AbsoluteUri, true, true, false, modify: true);
        await using var shell = builder.Build();
        shell.UseAntiforgery();
        shell.MapStaticAssets();
        shell.MapRazorComponents<BlobTestPage>().AddInteractiveServerRenderMode();
        await shell.StartAsync();
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(shell.Urls.Single());
        await page.GetByText("No matching blobs.").WaitForAsync();
        byte[] bytes = [0, 1, 2, 255];
        await page.Locator("input[type=file]").SetInputFilesAsync(new FilePayload
        {
            Name = "invoice", MimeType = "application/octet-stream", Buffer = bytes
        });
        await page.GetByText("invoice", new() { Exact = true }).WaitForAsync();
        Assert.Equal(bytes, await http.GetByteArrayAsync(Content));
        var transfer = await page.RunAndWaitForDownloadAsync(() => page.GetByText("Download", new() { Exact = true }).ClickAsync());
        Assert.Equal(bytes, await File.ReadAllBytesAsync((await transfer.PathAsync())!));
        // Change the selected object outside the pane before confirmation.
        await page.GetByText("Delete", new() { Exact = true }).ClickAsync();
        (await http.PutAsync(Content, new StringContent("replacement"))).EnsureSuccessStatusCode();
        await page.GetByText("Confirm deletion").ClickAsync();
        await page.GetByText("The blob already exists or has changed.", new() { Exact = false }).WaitForAsync();
        Assert.Equal("replacement", await http.GetStringAsync(Content));
        await page.GetByText("Refresh", new() { Exact = true }).ClickAsync();
        await page.GetByText("Delete", new() { Exact = true }).ClickAsync();
        await page.GetByText("Confirm deletion").ClickAsync();
        await page.GetByText("No matching blobs.").WaitForAsync();
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await http.GetAsync(Content)).StatusCode);
    }
}

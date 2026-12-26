using System.Net;
using CloudShell.BlobStorage.Client;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests
{
    [Fact]
    public async Task RoundTripsOpaqueNamesAndGuardsWritesAndDeletes()
    {
        using var http = await StartAsync();
        Authorize(http);
        var blobs = new BlobContainerClient(http, "orders");
        const string key = "../receipts/日本語 + #1?x=y&test=%2F";
        var first = await blobs.UploadAsync(key, new MemoryStream([1, 2, 3]), "image/png", createOnly: true);
        var listed = await blobs.ListAsync("../receipts/").SingleAsync();
        Assert.Equal(key, listed.Name);
        Assert.Equal("image/png", listed.ContentType);
        Assert.Equal(first.ETag, listed.ETag);
        await PreconditionFailed(() => blobs.UploadAsync(key, new MemoryStream([0]), createOnly: true));
        var second = await blobs.UploadAsync(key, new MemoryStream([7, 8]), ifMatch: first.ETag);
        Assert.NotEqual(first.ETag, second.ETag);
        await PreconditionFailed(() => blobs.UploadAsync(key, new MemoryStream([0]), ifMatch: first.ETag));
        await PreconditionFailed(() => blobs.DeleteAsync(key, first.ETag));
        using var bytes = new MemoryStream();
        await blobs.DownloadToAsync(key, bytes);
        Assert.Equal(new byte[] { 7, 8 }, bytes.ToArray());
        await blobs.DeleteAsync(key, second.ETag);
        Assert.False(await blobs.ListAsync().AnyAsync());
        Assert.Empty(root.GetFiles("*.blob", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ConcurrentReplacementsWithTheSameETagHaveOneWinner()
    {
        using var http = await StartAsync();
        Authorize(http);
        var blobs = new BlobContainerClient(http, "orders");
        var first = await blobs.UploadAsync("one", new MemoryStream([0]));
        var attempts = Enumerable.Range(1, 4).Select(async i =>
        {
            try
            {
                await blobs.UploadAsync("one", new MemoryStream([(byte)i]), ifMatch: first.ETag);
                return true;
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                return false;
            }
        });
        Assert.Single(await Task.WhenAll(attempts), won => won);
        Assert.Single(root.GetFiles("*.blob", SearchOption.AllDirectories));
    }

    private static async Task PreconditionFailed(Func<Task> operation)
    {
        var failure = await Assert.ThrowsAsync<HttpRequestException>(operation);
        Assert.Equal(HttpStatusCode.PreconditionFailed, failure.StatusCode);
    }
}

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace CloudShell.BlobStorage.Client;

public sealed record BlobInfo(string Name, long Length, string ContentType, string ETag, DateTimeOffset LastModified);

/// <summary>Preview client for one CloudShell blob container. The caller configures authentication on the HTTP client.</summary>
public sealed class BlobContainerClient
{
    private readonly HttpClient http;
    private readonly string path;

    public BlobContainerClient(HttpClient http, string container)
    {
        if (!Regex.IsMatch(container, @"\A[a-z0-9][a-z0-9-]{0,62}\z"))
            throw new ArgumentException("Invalid blob container name.", nameof(container));
        this.http = http;
        path = $"api/storage/v1/containers/{container}/blobs";
    }

    private string Content(string name) => $"{path}/content?name={Uri.EscapeDataString(name)}";

    /// <summary>Uploads and disposes the source stream. Supply the previous ETag to guard a replacement.</summary>
    public async Task<BlobInfo> UploadAsync(string name, Stream source,
        string contentType = "application/octet-stream", string? ifMatch = null, bool createOnly = false,
        CancellationToken cancellationToken = default)
    {
        if (createOnly && ifMatch is not null) throw new ArgumentException("Choose a single write condition.");
        using var request = new HttpRequestMessage(HttpMethod.Put, Content(name)) { Content = new StreamContent(source) };
        request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        if (ifMatch is not null) request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(ifMatch));
        if (createOnly) request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BlobInfo>(cancellationToken) ?? throw new InvalidDataException();
    }

    public async Task DownloadToAsync(string name, Stream destination, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync(Content(name), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(destination, cancellationToken);
    }

    public async IAsyncEnumerable<BlobInfo> ListAsync(string prefix = "",
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string? after = null;
        do
        {
            var page = await ListPageAsync(prefix, after, cancellationToken);
            foreach (var item in page.Items) yield return item;
            after = page.Next;
        } while (after is not null);
    }

    public async Task DeleteAsync(string name, string? ifMatch = null, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, Content(name));
        if (ifMatch is not null) request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(ifMatch));
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public sealed record Page(BlobInfo[] Items, string? Next);

    public async Task<Page> ListPageAsync(string prefix = "", string? after = null,
        CancellationToken cancellationToken = default)
    {
        var url = $"{path}?prefix={Uri.EscapeDataString(prefix)}&after={Uri.EscapeDataString(after ?? "")}";
        return await http.GetFromJsonAsync<Page>(url, cancellationToken) ?? throw new InvalidDataException();
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace CloudShell.BlobStorageService.Tests;

public sealed partial class BlobServiceTests : IAsyncDisposable
{
    private const string Audience = "blobs-test";
    private const string Issuer = "https://issuer.example.test";
    private const string Path = "/api/storage/v1/containers/orders/blobs";
    private const string Content = Path + "/content?name=invoice";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private readonly RSA key = RSA.Create(2048);
    private WebApplication? host;

    private async Task<HttpClient> StartAsync()
    {
        if (host is not null) await host.DisposeAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration["CloudShell:BlobStorage:Directory"] = root.FullName;
        builder.Configuration["CloudShell:BlobStorage:Containers:0"] = "orders";
        builder.Configuration["CloudShell:BlobStorage:Containers:1"] = "billing";
        builder.Configuration["Authentication:ServiceBearer:Enabled"] = "true";
        builder.Configuration["Authentication:ServiceBearer:Issuer"] = Issuer;
        builder.Configuration["Authentication:ServiceBearer:Audience"] = Audience;
        builder.Configuration["Authentication:ServiceBearer:SigningKeyPem"] = key.ExportSubjectPublicKeyInfoPem();
        host = BlobStorageHost.Build(builder);
        await host.StartAsync();
        return new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(host.Urls.Single()) };
    }

    private void Authorize(HttpClient http, string permissions = "read write delete", string audience = Audience, string? subject = null)
    {
        using var authority = new BuiltInAuthorityTokenService(Options.Create(new CloudShellAuthenticationOptions
        {
            BuiltInAuthority = new() { Issuer = Issuer, SigningKeyPem = key.ExportPkcs8PrivateKeyPem() }
        }));
        var claims = permissions.Split(' ').Select(permission => new Claim(CloudShellAuthorizationClaimTypes.ResourcePermission,
            ResourcePermissionClaimAuthorization.CreateResourcePermissionClaimValue("cloudshell.blob-container:orders", $"CloudShell.Storage/containers/blobs/{permission}/action")));
        if (subject is not null) claims = claims.Append(new Claim("sub", subject));
        http.DefaultRequestHeaders.Authorization = new("Bearer", authority.IssueToken(claims, audience, []).AccessToken);
    }

    [Fact]
    public async Task EnforcesAudienceContainerAndOperationPermissions()
    {
        using var client = await StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path)).StatusCode);
        Authorize(client, audience: "other");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path)).StatusCode);
        Authorize(client, "write");
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync(Content, new StringContent("data"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Content)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(Content)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync(Content.Replace("orders", "billing"), null)).StatusCode);
        Authorize(client, "read");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path.Replace("orders", "billing"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync(Content, null)).StatusCode);
        Assert.Equal("data", await client.GetStringAsync(Content));
    }

    [Fact]
    public async Task ExistingInlineObjectsRemainReadableUntilReplaced()
    {
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={System.IO.Path.Combine(root.FullName, "blobs.db")};Pooling=false"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE blobs (
                    container TEXT NOT NULL, name TEXT NOT NULL, media TEXT NOT NULL,
                    etag TEXT NOT NULL, modified INTEGER NOT NULL, content BLOB NOT NULL,
                    UNIQUE(container, name)
                );
                INSERT INTO blobs VALUES ('orders','invoice','text/plain','"old"',1,x'6F6C64');
                """;
            command.ExecuteNonQuery();
        }

        using var http = await StartAsync();
        Authorize(http);
        Assert.Equal("old", await http.GetStringAsync(Content));
        using var request = new HttpRequestMessage(HttpMethod.Put, Content) { Content = new StringContent("new") };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue("\"old\""));
        (await http.SendAsync(request)).EnsureSuccessStatusCode();
        var file = Assert.Single(root.GetFiles("*.blob", SearchOption.AllDirectories));
        Assert.Equal("new", await File.ReadAllTextAsync(file.FullName));
        file.Delete();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync(Content)).StatusCode);
    }

    [Fact]
    public async Task PersistsMetadataAndBytesAcrossRestartAndSupportsRanges()
    {
        using var first = await StartAsync();
        Authorize(first);
        var bytes = RandomNumberGenerator.GetBytes(200000);
        using var put = await first.PutAsync(Content, new ByteArrayContent(bytes));
        put.EnsureSuccessStatusCode();
        using var client = await StartAsync();
        Authorize(client);
        using var head = await client.SendAsync(new(HttpMethod.Head, Content));
        Assert.Equal(bytes.Length, head.Content.Headers.ContentLength);
        Assert.NotNull(put.Headers.ETag);
        Assert.Equal(put.Headers.ETag, head.Headers.ETag);
        using var request = new HttpRequestMessage(HttpMethod.Get, Content);
        request.Headers.Range = new RangeHeaderValue(65530, 65540);
        using var range = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.PartialContent, range.StatusCode);
        Assert.Equal(bytes[65530..65541], await range.Content.ReadAsByteArrayAsync());
        Assert.Equal(bytes, await client.GetByteArrayAsync(Content));
    }

    [Fact]
    public async Task PagesLiteralPrefixesAndSupportsEmptyBlobs()
    {
        using var client = await StartAsync();
        Authorize(client);
        foreach (var name in new[] { "a%/1", "a%/2", "A%/3", "anything" })
            (await client.PutAsync(Path + "/content?name=" + Uri.EscapeDataString(name), null)).EnsureSuccessStatusCode();
        var url = Path + "?prefix=a%25&limit=1";
        using var page = JsonDocument.Parse(await client.GetStringAsync(url));
        Assert.Equal("a%/1", page.RootElement.GetProperty("next").GetString());
        using var next = JsonDocument.Parse(await client.GetStringAsync(url + "&after=a%25%2F1"));
        Assert.Equal("a%/2", next.RootElement.GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, next.RootElement.GetProperty("next").ValueKind);
        Assert.Empty(await client.GetByteArrayAsync(Path + "/content?name=anything"));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Path + "?limit=0")).StatusCode);
    }

    public async ValueTask DisposeAsync()
    {
        if (host is not null) await host.DisposeAsync();
        key.Dispose();
        root.Delete(true);
    }
}

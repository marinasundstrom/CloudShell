using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Authentication;

namespace CloudShell.BlobStorageService;

public static class BlobStorageHost
{
    private const int MaxBytes = 64 * 1024 * 1024;

    public static WebApplication Build(WebApplicationBuilder builder)
    {
        var config = builder.Configuration.GetSection("CloudShell:BlobStorage");
        var containers = config.GetSection("Containers").Get<string[]>() ?? [];
        if (containers.Length == 0 || containers.Any(name => !Regex.IsMatch(name, @"\A[a-z0-9][a-z0-9-]{0,62}\z")))
            throw new InvalidOperationException("Configure CloudShell:BlobStorage:Containers with lowercase container names.");

        var authentication = builder.Configuration.GetSection(CloudShellAuthenticationOptions.SectionName)
            .Get<CloudShellAuthenticationOptions>() ?? new();
        var bearer = authentication.ServiceBearer;
        if (!bearer.Enabled || string.IsNullOrWhiteSpace(bearer.Audience) ||
            string.IsNullOrWhiteSpace(bearer.Issuer) || (string.IsNullOrWhiteSpace(bearer.SigningKeyPem) &&
            string.IsNullOrWhiteSpace(bearer.Authority) && string.IsNullOrWhiteSpace(bearer.MetadataAddress)))
            throw new InvalidOperationException("Configure Authentication:ServiceBearer with issuer, audience and a signing public key or authority.");

        var root = Path.GetFullPath(config["Directory"] ?? "Data/blobs", builder.Environment.ContentRootPath);
        builder.Services.AddSingleton(new LocalBlobStore(root));
        builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(authentication));
        builder.Services.AddSingleton<CloudShellBearerTokenValidationService>();
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = MaxBytes);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

        var app = builder.Build();
        app.UseCloudShellServiceBearerAuthentication();
        app.MapGet("/healthz", () => Results.Ok());
        var api = app.MapGroup("/api/storage/v1/containers/{container}/blobs");
        api.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "private, no-store";
            if (http.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();
            var container = (string)http.Request.RouteValues["container"]!;
            var permission = http.Request.Method switch
            {
                "PUT" => BlobContainerResourceOperationPermissions.Write,
                "DELETE" => BlobContainerResourceOperationPermissions.Delete,
                _ => BlobContainerResourceOperationPermissions.Read
            };
            if (!containers.Contains(container, StringComparer.Ordinal) ||
                !ResourcePermissionClaimAuthorization.HasResourcePermission(http.User, $"cloudshell.blob-container:{container}", permission))
                return Results.NotFound();
            return await next(context);
        });
        api.MapGet("/", List);
        api.MapMethods("/content", ["GET", "HEAD"], Download);
        api.MapPut("/content", Upload);
        api.MapDelete("/content", Delete);
        return app;
    }

    private static bool ValidKey(string key) =>
        Encoding.UTF8.GetByteCount(key) <= 1024 && !key.Any(char.IsControl);

    private static IResult List(LocalBlobStore store, string container, string? prefix, string? after, int limit = 100)
    {
        if (limit is < 1 or > 1000 || !ValidKey(prefix ?? "") || !ValidKey(after ?? "")) return Results.BadRequest();
        var page = store.List(container, prefix ?? "", after ?? "", limit + 1);
        return Results.Ok(new { items = page.Take(limit), next = page.Count > limit ? page[limit - 1].Name : null });
    }

    private static IResult Download(LocalBlobStore store, HttpResponse response, string container, string name)
    {
        if (string.IsNullOrEmpty(name) || !ValidKey(name)) return Results.BadRequest();
        if (store.Read(container, name, response.RegisterForDispose) is not { } blob) return Results.NotFound();
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentDisposition = "attachment";
        return Results.Stream(blob.Content, blob.Info.ContentType, lastModified: blob.Info.LastModified,
            entityTag: new(blob.Info.ETag), enableRangeProcessing: true);
    }

    private static async Task<IResult> Upload(LocalBlobStore store, HttpRequest request,
        string container, string name, CancellationToken token)
    {
        var match = request.Headers.IfMatch.FirstOrDefault();
        var createOnly = request.Headers.IfNoneMatch.Count != 0;
        if (string.IsNullOrEmpty(name) || !ValidKey(name) || request.Headers.IfMatch.Count > 1 ||
            createOnly && (request.Headers.IfNoneMatch.ToString() != "*" || match is not null) ||
            request.ContentType?.Any(c => c is < ' ' or > '~') == true ||
            !MediaTypeHeaderValue.TryParse(request.ContentType ?? "application/octet-stream", out var media))
            return Results.BadRequest();
        if (request.ContentLength > MaxBytes) return Results.StatusCode(413);

        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using var temp = new FileStream(path, options);
        var buffer = new byte[65536];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, token)) > 0)
        {
            if (temp.Length + read > MaxBytes) return Results.StatusCode(413);
            await temp.WriteAsync(buffer.AsMemory(0, read), token);
        }
        var result = store.Put(container, name, media.ToString(), temp, match, createOnly, token);
        if (result is null) return Results.StatusCode(412);
        request.HttpContext.Response.Headers.ETag = result.ETag;
        return Results.Ok(result);
    }

    private static IResult Delete(LocalBlobStore store, HttpRequest request, string container, string name)
    {
        if (string.IsNullOrEmpty(name) || !ValidKey(name) || request.Headers.IfMatch.Count > 1 ||
            request.Headers.IfNoneMatch.Count != 0) return Results.BadRequest();
        var match = request.Headers.IfMatch.FirstOrDefault();
        return store.Delete(container, name, match) ? Results.NoContent() :
            match is null ? Results.NotFound() : Results.StatusCode(412);
    }
}

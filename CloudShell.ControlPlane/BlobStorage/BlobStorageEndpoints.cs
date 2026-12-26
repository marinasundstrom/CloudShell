using System.Net.Http.Headers;
using System.Text;
using CloudShell.Abstractions.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CloudShell.BlobStorageService;

public static class BlobStorageEndpoints
{
    private const int MaxBytes = 64 * 1024 * 1024;

    public static void AddLocalBlobStorage(this IServiceCollection services, string directory, string? filesDirectory = null) =>
        services.AddSingleton(_ => new LocalBlobStore(directory, filesDirectory));

    public static void MapBlobStorage(this IEndpointRouteBuilder endpoints,
        Func<HttpContext, string, string, ValueTask<bool>> authorize, Action? validateStorage = null)
    {
        var api = endpoints.MapGroup("/api/storage/v1/containers/{container}/blobs").AllowAnonymous();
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
            if (!await authorize(http, container, permission)) return Results.NotFound();
            if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = MaxBytes;
            try
            {
                validateStorage?.Invoke();
                return await next(context);
            }
            catch (BadHttpRequestException error) when (error.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        });
        api.MapGet("/", List);
        api.MapMethods("/content", ["GET", "HEAD"], Download);
        api.MapPut("/content", Upload);
        api.MapDelete("/content", Delete);
    }

    // Resolve only after admission and storage checks so a rejected request cannot open SQLite.
    private static LocalBlobStore Store(HttpContext http) => http.RequestServices.GetRequiredService<LocalBlobStore>();

    private static bool ValidKey(string key) =>
        Encoding.UTF8.GetByteCount(key) <= 1024 && !key.Any(char.IsControl);

    private static IResult List(HttpContext http, string container, string? prefix, string? after, int limit = 100)
    {
        if (limit is < 1 or > 1000 || !ValidKey(prefix ?? "") || !ValidKey(after ?? "")) return Results.BadRequest();
        var page = Store(http).List(container, prefix ?? "", after ?? "", limit + 1);
        return Results.Ok(new { items = page.Take(limit), next = page.Count > limit ? page[limit - 1].Name : null });
    }

    private static IResult Download(HttpContext http, HttpResponse response, string container, string name)
    {
        if (string.IsNullOrEmpty(name) || !ValidKey(name)) return Results.BadRequest();
        if (Store(http).Read(container, name, response.RegisterForDispose) is not { } blob) return Results.NotFound();
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentDisposition = "attachment";
        return Results.Stream(blob.Content, blob.Info.ContentType, lastModified: blob.Info.LastModified,
            entityTag: new(blob.Info.ETag), enableRangeProcessing: true);
    }

    private static async Task<IResult> Upload(HttpContext http, HttpRequest request,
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

        var result = await Store(http).PutAsync(container, name, media.ToString(), request.Body, match, createOnly, MaxBytes, token);
        if (result is null) return Results.StatusCode(412);
        request.HttpContext.Response.Headers.ETag = result.ETag;
        return Results.Ok(result);
    }

    private static IResult Delete(HttpContext http, HttpRequest request, string container, string name)
    {
        if (string.IsNullOrEmpty(name) || !ValidKey(name) || request.Headers.IfMatch.Count > 1 ||
            request.Headers.IfNoneMatch.Count != 0) return Results.BadRequest();
        var match = request.Headers.IfMatch.FirstOrDefault();
        return Store(http).Delete(container, name, match) ? Results.NoContent() :
            match is null ? Results.NotFound() : Results.StatusCode(412);
    }
}

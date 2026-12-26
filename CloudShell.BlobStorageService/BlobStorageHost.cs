using System.Text.RegularExpressions;
using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Authentication;

namespace CloudShell.BlobStorageService;

public static class BlobStorageHost
{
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
        builder.Services.AddLocalBlobStorage(root);
        builder.Services.AddSingleton(Microsoft.Extensions.Options.Options.Create(authentication));
        builder.Services.AddSingleton<CloudShellBearerTokenValidationService>();
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

        var app = builder.Build();
        app.UseCloudShellServiceBearerAuthentication();
        app.MapGet("/healthz", () => Results.Ok());
        app.MapBlobStorage((http, container, permission) => ValueTask.FromResult(
            containers.Contains(container, StringComparer.Ordinal) &&
            ResourcePermissionClaimAuthorization.HasResourcePermission(http.User, $"cloudshell.blob-container:{container}", permission)));
        return app;
    }
}

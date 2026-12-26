using CloudShell.BlobStorage.Client;
using Spectre.Console;
using System.Net.Http.Headers;
using System.Text.Json;

namespace CloudShell.Cli;

internal sealed record BlobCommand(string Action, Uri Endpoint, string Container, string? Name, string? FilePath,
    string? Match, string Prefix, string ContentType) : CliCommand
{
    internal static BlobCommand Parse(string[] args)
    {
        var options = OptionReader.Read(args);
        var parts = options.Positionals;
        var action = parts.FirstOrDefault();
        var count = action switch
        {
            "list" => 2,
            "delete" => 3,
            "upload" or "download" => 4,
            _ => throw new CliUsageException("Choose blob list, upload, download or delete.")
        };
        if (parts.Count != count || parts.Any(string.IsNullOrEmpty))
            throw new CliUsageException($"Invalid arguments for blob {action}.");
        var endpoint = options.ReadOptionalUri("--endpoint");
        if (endpoint is null || endpoint.Scheme == "http" && !endpoint.IsLoopback ||
            endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
            throw new CliUsageException("Supply --endpoint with HTTPS or loopback HTTP and no credentials, query or fragment.");
        var match = action is "upload" or "delete" ? options.ReadOptionalString("--if-match") : null;
        if (match is not null && (!EntityTagHeaderValue.TryParse(match, out var tag) || tag.IsWeak || tag.Tag == "*"))
            throw new CliUsageException("Supply one quoted ETag with --if-match.");
        var prefix = action == "list" ? options.ReadString("--prefix", "") : "";
        var media = action == "upload" ? options.ReadString("--content-type", "application/octet-stream") : "";
        options.ThrowIfUnreadOptions();
        return new(action!, endpoint, parts[1], parts.ElementAtOrDefault(2), parts.ElementAtOrDefault(3), match, prefix, media);
    }

    internal async Task<int> ExecuteAsync(IAnsiConsole console, CancellationToken token)
    {
        var bearer = Environment.GetEnvironmentVariable("CLOUDSHELL_BLOB_TOKEN");
        if (string.IsNullOrWhiteSpace(bearer)) throw new CliUsageException("Set CLOUDSHELL_BLOB_TOKEN for storage access.");
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(Endpoint.AbsoluteUri.TrimEnd('/') + "/")
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        var client = new BlobContainerClient(http, Container);
        switch (Action)
        {
            case "list":
                await foreach (var item in client.ListAsync(Prefix, token))
                    console.Profile.Out.Writer.WriteLine(JsonSerializer.Serialize(item, JsonSerializerOptions.Web));
                break;
            case "upload":
                await using (var stream = File.OpenRead(FilePath!))
                {
                    var uploaded = await client.UploadAsync(Name!, stream, ContentType, Match, Match is null, token);
                    console.Profile.Out.Writer.WriteLine(JsonSerializer.Serialize(uploaded, JsonSerializerOptions.Web));
                }
                break;
            case "download":
                var destination = Path.GetFullPath(FilePath!);
                var temp = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
                try
                {
                    await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        await client.DownloadToAsync(Name!, output, token);
                    File.Move(temp, destination);
                }
                finally { File.Delete(temp); }
                break;
            case "delete":
                await client.DeleteAsync(Name!, Match, token);
                break;
        }
        return 0;
    }
}

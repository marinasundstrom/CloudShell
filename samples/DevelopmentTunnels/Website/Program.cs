var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("remote", client => client.Timeout = TimeSpan.FromSeconds(15));
var app = builder.Build();
app.MapGet("/", () => "Hello from a local CloudShell website.");
app.MapGet("/remote", async (IHttpClientFactory clients, IConfiguration configuration, CancellationToken token) =>
{
    var address = configuration["services:remote-website:https:0"];
    if (address is null) return Results.Problem("No public website endpoint was selected for this resource.");
    using var response = await clients.CreateClient("remote").GetAsync(address, token);
    return Results.Text(await response.Content.ReadAsStringAsync(token), statusCode: (int)response.StatusCode);
});
app.Run();

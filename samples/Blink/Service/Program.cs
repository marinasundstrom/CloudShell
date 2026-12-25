using Blink;
using Blink.Client;
using Blink.Contracts;
using Blink.Service;
using CloudShell.DeviceRegistry.Client;
using Microsoft.AspNetCore.SignalR;
using MyServiceBus;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
var key = BlinkSettings.Required("BLINK_OPERATOR_KEY");
builder.Services.AddSignalR();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpClient<Inventory>();
builder.Services.AddServiceBus(bus =>
{
    bus.UseBlinkMqtt();
    var endpoint = builder.Configuration["BLINK_INSTANCE"] ?? "blink-service";
    bus.AddConsumer<CompletionHandler, BlinkCompleted>(endpoint);
    bus.AddConsumer<CompletionHandler, LedStateReported>(endpoint);
});
var app = builder.Build();
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if ((path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs/blink"))
        && context.Request.Headers["X-Blink-Key"].ToString() != key)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }
    await next();
});
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapHub<BlinkHub>("/hubs/blink");
app.MapGet("/api/devices", (Inventory inventory, CancellationToken token) => inventory.ListAsync(token));
app.MapPost("/api/devices/{id}/blink", (string id, Inventory inventory, IMessageBus bus, CancellationToken token) =>
    DispatchDevice(id, null, inventory, bus, token));
app.MapPut("/api/devices/{id}/state", (string id, SetStateRequest request, Inventory inventory, IMessageBus bus, CancellationToken token) =>
    DispatchDevice(id, request.IsOn, inventory, bus, token));
app.MapPost("/api/groups/{group}/blink", (string group, Inventory inventory, IMessageBus bus, CancellationToken token) =>
    DispatchGroup(group, null, inventory, bus, token));
app.MapPut("/api/groups/{group}/state", (string group, SetStateRequest request, Inventory inventory, IMessageBus bus, CancellationToken token) =>
    DispatchGroup(group, request.IsOn, inventory, bus, token));
await app.RunAsync();

static async Task<IResult> DispatchDevice(string id, bool? state, Inventory inventory, IMessageBus bus, CancellationToken token)
{
    if (!(await inventory.ListAsync(token)).Any(device => device.DeviceId == id))
        return Results.NotFound();
    var commandId = Guid.NewGuid().ToString("N");
    await SendCommand(bus, id, commandId, state, token);
    return Results.Accepted(value: new CommandReceipt(commandId));
}

static async Task<IResult> DispatchGroup(string group, bool? state, Inventory inventory, IMessageBus bus, CancellationToken token)
{
    var members = (await inventory.ListAsync(token)).Where(device => device.Group == group).ToArray();
    if (members.Length == 0) return Results.NotFound();

    var commandId = Guid.NewGuid().ToString("N");
    var ids = members.Select(member => member.DeviceId).ToArray();
    var entity = Uri.EscapeDataString(BlinkSettings.GroupEntity(group));
    var topic = await bus.GetSendEndpoint(new Uri("exchange:" + entity));
    var operation = state switch { true => "on", false => "off", null => "blink" };
    await topic.Send(new LedGroupCommand(group, commandId, operation, ids), cancellationToken: token);
    return Results.Accepted(value: new GroupReceipt(commandId, ids));

}

static async Task SendCommand(IMessageBus bus, string id, string commandId, bool? state, CancellationToken token)
{
    var target = await bus.GetSendEndpoint(new Uri("queue:blink-" + Uri.EscapeDataString(id)));
    if (state.HasValue)
        await target.Send(new SetLedState(id, commandId, state.Value), cancellationToken: token);
    else
        await target.Send(new BlinkCommand(id, commandId), cancellationToken: token);
}

sealed class Inventory(HttpClient http)
{
    public async Task<DeviceSummary[]> ListAsync(CancellationToken token)
    {
        var url = BlinkSettings.RegistryUrl;
        var bearer = await BlinkSettings.TokenAsync(http, new Uri(url, "/api/auth/v1/token"),
            "device-registry-admin", BlinkSettings.Required("BLINK_REGISTRY_SECRET"), token);
        var devices = await new DeviceRegistryClient(url, http).GetDevicesAsync(BlinkSettings.RegistryId, bearer, token);
        return devices.Where(d => d.Status == "active" && d.Subject.StartsWith("blink/", StringComparison.Ordinal))
            .Select(d => new DeviceSummary(d.DeviceId, d.Subject, d.Properties.GetValueOrDefault("ledGroup") ?? "workbench", d.Presence,
                d.Properties.GetValueOrDefault("ledState") switch { "on" => true, "off" => false, _ => null })).ToArray();
    }
}

sealed class BlinkHub : Hub { }
sealed class CompletionHandler(IHubContext<BlinkHub> hub) : IConsumer<BlinkCompleted>, IConsumer<LedStateReported>
{
    public Task Consume(ConsumeContext<BlinkCompleted> context) =>
        hub.Clients.All.SendAsync("BlinkCompleted", new Completion(context.Message.DeviceId, context.Message.CommandId),
            context.CancellationToken);

    public Task Consume(ConsumeContext<LedStateReported> context)
    {
        var report = context.Message;
        return hub.Clients.All.SendAsync("LedStateReported",
            new StateReport(report.DeviceId, report.CommandId, report.IsOn, report.Changed), context.CancellationToken);
    }
}

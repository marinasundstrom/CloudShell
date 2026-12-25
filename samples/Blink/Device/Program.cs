using Blink;
using Blink.Contracts;
using CloudShell.DeviceRegistry.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MyServiceBus;
using System.Device.Gpio;

var builder = Host.CreateApplicationBuilder(args);
using var http = new HttpClient();
var registry = new DeviceRegistryClient(BlinkSettings.RegistryUrl, http);
var group = Environment.GetEnvironmentVariable("BLINK_GROUP") ?? "workbench";
if (group.Length is < 1 or > 64 || !group.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
    throw new ArgumentException("BLINK_GROUP must contain 1–64 letters, digits, hyphens or underscores.");
var enrollment = await registry.EnrollDeviceAsync(BlinkSettings.RegistryId,
    "blink/" + (Environment.GetEnvironmentVariable("BLINK_NAME") ?? Environment.MachineName),
    BlinkSettings.Required("BLINK_ENROLLMENT_TOKEN"), new Dictionary<string, string> { ["deviceType"] = "blink" },
    properties: new Dictionary<string, string> { ["ledGroup"] = group });
builder.Services.AddSingleton(enrollment);
builder.Services.AddSingleton(registry);
builder.Services.AddSingleton(http);
builder.Services.AddSingleton<Led>();
builder.Services.AddSingleton<LightCommands>();
builder.Services.AddSingleton<DeviceReporter>();
builder.Services.AddHostedService<Heartbeat>();
builder.Services.AddServiceBus(bus =>
{
    bus.UseBlinkMqtt();
    var endpoint = "blink-" + enrollment.DeviceId;
    bus.AddConsumer<BlinkHandler, BlinkCommand>(endpoint);
    bus.AddConsumer<BlinkHandler, SetLedState>(endpoint);
});
using var host = builder.Build();
var bus = host.Services.GetRequiredService<IMessageBus>();
var commands = host.Services.GetRequiredService<LightCommands>();
await bus.AddHandler<LedGroupCommand>("groups-" + enrollment.DeviceId, BlinkSettings.GroupEntity(group), context =>
{
    var message = context.Message;
    if (message.Group != group || !message.Members.Contains(enrollment.DeviceId)) return Task.CompletedTask;
    return message.Operation switch
    {
        "on" => commands.ApplyAsync(message.CommandId, true, context.CancellationToken),
        "off" => commands.ApplyAsync(message.CommandId, false, context.CancellationToken),
        "blink" => commands.ApplyAsync(message.CommandId, null, context.CancellationToken),
        _ => Task.CompletedTask
    };
});
await host.RunAsync();

sealed class BlinkHandler(DeviceEnrollmentResponse device, LightCommands commands)
    : IConsumer<BlinkCommand>, IConsumer<SetLedState>
{
    public Task Consume(ConsumeContext<BlinkCommand> context) => context.Message.DeviceId == device.DeviceId
        ? commands.ApplyAsync(context.Message.CommandId, null, context.CancellationToken) : Task.CompletedTask;

    public Task Consume(ConsumeContext<SetLedState> context) => context.Message.DeviceId == device.DeviceId
        ? commands.ApplyAsync(context.Message.CommandId, context.Message.IsOn, context.CancellationToken) : Task.CompletedTask;
}

sealed class LightCommands(Led led, DeviceEnrollmentResponse device, IMessageBus bus, DeviceReporter reporter) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1);

    public async Task ApplyAsync(string commandId, bool? requestedState, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (requestedState is bool value)
            {
                var changed = led.Set(value);
                await bus.Publish(new LedStateReported(device.DeviceId, commandId, led.IsOn, changed), cancellationToken: token);
                await reporter.ReportAsync(token);
            }
            else
            {
                await led.PulseAsync(token);
                await bus.Publish(new BlinkCompleted(device.DeviceId, commandId), cancellationToken: token);
            }
        }
        finally { gate.Release(); }
    }

    public void Dispose() => gate.Dispose();
}

sealed class Led : IDisposable
{
    private readonly int pin;
    private readonly GpioController? gpio;
    public Led()
    {
        if (Environment.GetEnvironmentVariable("BLINK_GPIO") is { } configured)
        {
            pin = int.Parse(configured);
            gpio = new GpioController();
            gpio.OpenPin(pin, PinMode.Output, PinValue.Low);
        }
    }
    private volatile bool isOn;
    public bool IsOn => isOn;

    public bool Set(bool value)
    {
        if (isOn == value) return false;
        Write(value);
        isOn = value;
        return true;
    }

    private void Write(bool value)
    {
        gpio?.Write(pin, value ? PinValue.High : PinValue.Low);
        Console.WriteLine(value ? "LED on" : "LED off");
    }

    public async Task PulseAsync(CancellationToken token)
    {
        var initial = IsOn;
        try
        {
            Write(!initial);
            await Task.Delay(350, token);
        }
        finally
        {
            Write(initial);
        }
    }
    public void Dispose() => gpio?.Dispose();
}

sealed class DeviceReporter(DeviceRegistryClient registry, DeviceEnrollmentResponse device, HttpClient http,
    Led led, ILogger<DeviceReporter> logger) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1);

    public async Task ReportAsync(CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            var endpoint = new Uri(BlinkSettings.RegistryUrl, "/api/auth/v1/token");
            var bearer = await BlinkSettings.TokenAsync(http, endpoint, device.ClientId, device.ClientSecret, token);
            var properties = new Dictionary<string, string> { ["ledState"] = led.IsOn ? "on" : "off" };
            await registry.SendHeartbeatAsync(BlinkSettings.RegistryId, device.DeviceId, bearer,
                properties, source: "blink", cancellationToken: token);
        }
        catch (HttpRequestException ex) { logger.LogWarning(ex, "Device heartbeat failed"); }
        finally { gate.Release(); }
    }

    public void Dispose() => gate.Dispose();
}

sealed class Heartbeat(DeviceReporter reporter) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await reporter.ReportAsync(token);
            await Task.Delay(TimeSpan.FromSeconds(30), token);
        }
    }
}

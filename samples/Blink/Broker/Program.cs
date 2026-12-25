using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Broker>();
await builder.Build().RunAsync();

sealed class Broker : IHostedService, IDisposable
{
    private readonly MqttServer server;
    public Broker()
    {
        var password = Environment.GetEnvironmentVariable("BLINK_MQTT_PASSWORD");
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        var bind = IPAddress.Parse(Environment.GetEnvironmentVariable("BLINK_LISTEN_IP") ?? "127.0.0.1");
        var port = int.Parse(Environment.GetEnvironmentVariable("BLINK_BROKER_PORT") ?? "7283");
        var factory = new MqttFactory();
        server = factory.CreateMqttServer(factory.CreateServerOptionsBuilder().WithDefaultEndpoint()
            .WithDefaultEndpointBoundIPAddress(bind).WithDefaultEndpointBoundIPV6Address(IPAddress.IPv6Loopback).WithDefaultEndpointPort(port).Build());
        server.ValidatingConnectionAsync += connection =>
        {
            if (connection.UserName != "blink" || connection.Password != password)
                connection.ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword;
            return Task.CompletedTask;
        };
    }
    public Task StartAsync(CancellationToken token) => server.StartAsync();
    public Task StopAsync(CancellationToken token) => server.StopAsync();
    public void Dispose() => server.Dispose();
}

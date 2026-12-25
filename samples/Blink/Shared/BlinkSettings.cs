using MyServiceBus;
using System.Net.Http.Json;
using System.Text.Json;

namespace Blink;

public static class BlinkSettings
{
    public const string RegistryId = "iot.device-registry:blink-devices";
    public static string GroupEntity(string group) => "blink-group-" + group;
    public static Uri RegistryUrl => new(Environment.GetEnvironmentVariable("BLINK_REGISTRY") ?? "http://localhost:7280");
    public static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value :
            throw new InvalidOperationException($"Set {name} before starting Blink.");

    public static void UseBlinkMqtt(this IBusRegistrationConfigurator registration) =>
        registration.UsingMqtt(new UriBuilder("mqtt", Environment.GetEnvironmentVariable("BLINK_BROKER") ?? "localhost",
            int.Parse(Environment.GetEnvironmentVariable("BLINK_BROKER_PORT") ?? "7283")).Uri,
            options => options.WithCredentials("blink", Required("BLINK_MQTT_PASSWORD")));

    public static async Task<string> TokenAsync(HttpClient client, Uri endpoint, string id, string secret, CancellationToken token)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials", ["client_id"] = id,
            ["client_secret"] = secret, ["scope"] = "ControlPlane.Access"
        });
        using var response = await client.PostAsync(endpoint, form, token);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(token);
        return body.GetProperty("access_token").GetString() ?? throw new JsonException("Missing access token.");
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Blink.Client;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(DeviceSummary[]))]
[JsonSerializable(typeof(Completion))]
[JsonSerializable(typeof(CommandReceipt))]
[JsonSerializable(typeof(GroupReceipt))]
[JsonSerializable(typeof(StateReport))]
[JsonSerializable(typeof(SetStateRequest))]
internal partial class BlinkJsonContext : JsonSerializerContext { }

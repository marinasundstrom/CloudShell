namespace Blink.Client;

public sealed record DeviceSummary(string DeviceId, string Subject, string Group, string? Presence, bool? IsOn);
public sealed record Completion(string DeviceId, string CommandId);
public sealed record CommandReceipt(string CommandId);
public sealed record GroupReceipt(string CommandId, string[] Members);
public sealed record SetStateRequest([property: System.Text.Json.Serialization.JsonRequired] bool IsOn);
public sealed record StateReport(string DeviceId, string CommandId, bool IsOn, bool Changed);

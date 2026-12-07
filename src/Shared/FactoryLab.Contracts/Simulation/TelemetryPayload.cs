namespace FactoryLab.Contracts.Simulation;

public enum MachineState { Idle, Running, Alarm, Maintenance, Completed }

public enum ConnectionState { Disconnected, Connecting, Connected }

public enum MessageKind { Telemetry, Status, Alarm, Heartbeat, Production }

/// <summary>MQTT JSON payload published by every virtual device (schemaVersion 1).</summary>
public sealed record DevicePayload
{
    public int SchemaVersion { get; init; } = 1;
    public required string MessageId { get; init; }
    public required string RunId { get; init; }
    public required string DeviceId { get; init; }
    public DateTimeOffset Timestamp { get; init; }
    public long Sequence { get; init; }
    public MachineState Status { get; init; }
    public string? Connection { get; init; }
    public IReadOnlyDictionary<string, object?>? Data { get; init; }
}

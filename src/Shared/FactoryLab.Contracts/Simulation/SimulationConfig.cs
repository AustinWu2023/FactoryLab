namespace FactoryLab.Contracts.Simulation;

public enum ScenarioAction
{
    CounterReset,
    Disconnect,
    DuplicateMessage,
    DropMessages,
    SensorSpike,
    OutOfOrder,
    Fault,
    Reset,
    Maintain,
    Finish,
}

/// <summary>A scheduled fault-injection / state step. Parameters: Count (Drop/OutOfOrder), Field + Magnitude (SensorSpike).</summary>
public sealed record ScenarioStepConfig
{
    public int AtSeconds { get; init; }
    public required string DeviceCode { get; init; }
    public ScenarioAction Action { get; init; }
    public int? DurationSeconds { get; init; }
    public int? Count { get; init; }
    public string? Field { get; init; }
    public double? Magnitude { get; init; }
}

public sealed record DeviceSimulationConfig
{
    public Guid DeviceId { get; init; }
    public required string DeviceCode { get; init; }
    public DeviceType DeviceType { get; init; }
    public required string FactoryCode { get; init; }
    public required string LineCode { get; init; }
    public int PublishIntervalMs { get; init; } = 1000;
    /// <summary>Base topic, e.g. "factory/{factoryId}/{lineId}/{deviceId}"; the message kind is appended.</summary>
    public string TopicTemplate { get; init; } = DefaultTopicTemplate;
    public int Qos { get; init; } = 1;
    public int CycleTimeMs { get; init; } = 10_000;
    public int PartsPerCycle { get; init; } = 1;
    public int? TargetPartCount { get; init; }
    public Guid TemplateVersionId { get; init; }
    public required IReadOnlyList<FieldDefinition> Fields { get; init; }

    public const string DefaultTopicTemplate = "factory/{factoryId}/{lineId}/{deviceId}";
}

/// <summary>Immutable configuration snapshot sent with StartSimulation; the Worker never reads the API database.</summary>
public sealed record SimulationConfigSnapshot
{
    public Guid RunId { get; init; }
    public int Seed { get; init; }
    public int DurationSeconds { get; init; }
    public string EngineVersion { get; init; } = SimulationLimits.EngineVersion;
    public Guid? ScenarioId { get; init; }
    public required IReadOnlyList<DeviceSimulationConfig> Devices { get; init; }
    public IReadOnlyList<ScenarioStepConfig> Steps { get; init; } = [];
}

public static class SimulationLimits
{
    public const string EngineVersion = "1.0.0";
    public const int MaxDevices = 100;
    public const int MinPublishIntervalMs = 100;
    public const int MaxDurationSeconds = 3600;
    public const int MaxActiveRuns = 1;
    public static readonly int[] SupportedQos = [0, 1];
}

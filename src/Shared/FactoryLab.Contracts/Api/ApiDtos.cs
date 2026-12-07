using System.Text.Json;
using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Contracts.Api;

// HTTP request/response DTOs shared by the API host and the Blazor Web client. No EF entities here.

public sealed record PageQuery
{
    public int? Page { get; set; }
    public int? PageSize { get; set; }
}

// ---- Factory hierarchy ----
public sealed record FactoryDto(Guid Id, string Code, string Name, DateTimeOffset CreatedAt);
public sealed record ProductionLineDto(Guid Id, Guid FactoryId, string Code, string Name);
public sealed record StationDto(Guid Id, Guid LineId, string Code, string Name);
public sealed record ProductionLineDetailDto(Guid Id, Guid FactoryId, string Code, string Name, IReadOnlyList<StationDto> Stations);
public sealed record FactoryDetailDto(Guid Id, string Code, string Name, DateTimeOffset CreatedAt, IReadOnlyList<ProductionLineDetailDto> Lines);

public sealed record CreateFactoryRequest
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed record RenameRequest
{
    public string Name { get; set; } = "";
}

public sealed record CreateLineRequest
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed record CreateStationRequest
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

// ---- Templates ----
public sealed record TemplateDto(
    Guid Id, string Code, string Name, DeviceType DeviceType, string? Description, bool BuiltIn,
    int LatestVersion, Guid LatestVersionId, DateTimeOffset CreatedAt);

public sealed record TemplateVersionDto(Guid Id, Guid TemplateId, int Version, IReadOnlyList<FieldDefinition> Fields, DateTimeOffset CreatedAt);

public sealed record TemplateDetailDto(TemplateDto Template, IReadOnlyList<TemplateVersionDto> Versions);

public sealed record CreateTemplateRequest
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DeviceType DeviceType { get; set; }
    public string? Description { get; set; }
    public List<FieldDefinition> Fields { get; set; } = [];
}

public sealed record CreateTemplateVersionRequest
{
    public List<FieldDefinition> Fields { get; set; } = [];
}

// ---- Devices ----
public sealed record DeviceDto(
    Guid Id, Guid StationId, Guid FactoryId, Guid TemplateVersionId, string Code, string Name, DeviceType Type, bool Enabled,
    int PublishIntervalMs, string TopicTemplate, int Qos, int CycleTimeMs, int PartsPerCycle, int? TargetPartCount,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record UpsertDeviceRequest
{
    public Guid StationId { get; set; }
    public Guid TemplateVersionId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DeviceType Type { get; set; }
    public bool Enabled { get; set; } = true;
    public int PublishIntervalMs { get; set; } = 1000;
    public string? TopicTemplate { get; set; }
    public int Qos { get; set; } = 1;
    public int CycleTimeMs { get; set; } = 10_000;
    public int PartsPerCycle { get; set; } = 1;
    public int? TargetPartCount { get; set; }
}

// ---- Scenarios ----
public sealed record ScenarioDto(
    Guid Id, string Name, string? Description, int DurationSeconds, int Seed,
    IReadOnlyList<ScenarioStepConfig> Steps, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record UpsertScenarioRequest
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int DurationSeconds { get; set; } = 60;
    public int Seed { get; set; } = 42;
    public List<ScenarioStepConfig> Steps { get; set; } = [];
}

// ---- Simulation runs ----
public enum SimulationRunStatus { Pending, Running, Stopping, Completed, Stopped, Failed, Interrupted }

public sealed record StartSimulationRunRequest
{
    /// <summary>Optional scenario; supplies duration, seed and steps unless overridden.</summary>
    public Guid? ScenarioId { get; set; }
    /// <summary>Devices to simulate; empty/null = all enabled devices.</summary>
    public List<Guid>? DeviceIds { get; set; }
    public int? DurationSeconds { get; set; }
    public int? Seed { get; set; }
}

public sealed record StartSimulationRunResponse(Guid RunId, SimulationRunStatus Status);

public sealed record SimulationRunDto(
    Guid Id, SimulationRunStatus Status, Guid? ScenarioId, int Seed, int DurationSeconds, int DeviceCount,
    DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, DateTimeOffset? LastHeartbeatAt,
    string? Error, SimulationCounters? Counters);

public sealed record SimulationRunDetailDto(SimulationRunDto Run, SimulationConfigSnapshot Config);

// ---- Monitoring ----
public sealed record DeviceSnapshotDto(
    string DeviceKey, string FactoryCode, string LineCode, string DeviceCode, string? RunId, long Sequence,
    string? Status, string? Connection, string LastMessageKind, JsonElement? Data,
    DateTimeOffset? Timestamp, DateTimeOffset ReceivedAt, long MessageCount);

public static class MonitoringHub
{
    public const string Path = "/hubs/monitoring";
    public const string DashboardGroup = "dashboard";
    public static string RunGroup(Guid runId) => $"run:{runId:N}";

    // Server -> client
    public const string SnapshotsUpdated = "SnapshotsUpdated";
    public const string RunStatusChanged = "RunStatusChanged";

    // Client -> server
    public const string SubscribeDashboard = "SubscribeDashboard";
    public const string SubscribeRun = "SubscribeRun";
    public const string UnsubscribeRun = "UnsubscribeRun";
}

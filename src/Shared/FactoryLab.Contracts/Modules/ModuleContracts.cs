using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Contracts.Modules;

// Public, in-process contracts used for cross-module calls. Implementations stay internal to each module.

public sealed record StationPath(Guid StationId, string StationCode, Guid LineId, string LineCode, Guid FactoryId, string FactoryCode);

public interface IFactoryHierarchyQueries
{
    Task<StationPath?> GetStationPathAsync(Guid stationId, CancellationToken ct);
    Task<IReadOnlyDictionary<Guid, StationPath>> GetStationPathsAsync(IReadOnlyCollection<Guid> stationIds, CancellationToken ct);
}

public sealed record TemplateVersionInfo(
    Guid Id, Guid TemplateId, string TemplateCode, int Version, DeviceType DeviceType, IReadOnlyList<FieldDefinition> Fields);

public interface ITemplateQueries
{
    Task<IReadOnlyDictionary<Guid, TemplateVersionInfo>> GetVersionsAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken ct);
}

public sealed record DeviceInfo(
    Guid Id, string Code, string Name, DeviceType Type, bool Enabled,
    Guid StationId, Guid FactoryId, Guid TemplateVersionId,
    int PublishIntervalMs, string TopicTemplate, int Qos, int CycleTimeMs, int PartsPerCycle, int? TargetPartCount);

public interface IDeviceQueries
{
    /// <param name="ids">null = all devices.</param>
    Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(IReadOnlyCollection<Guid>? ids, bool enabledOnly, CancellationToken ct);
    Task<bool> AnyOnStationAsync(Guid stationId, CancellationToken ct);
    Task<bool> AnyUsingTemplateVersionsAsync(IReadOnlyCollection<Guid> templateVersionIds, CancellationToken ct);
    Task<IReadOnlySet<string>> GetExistingCodesAsync(IReadOnlyCollection<string> codes, CancellationToken ct);
}

public sealed record ScenarioInfo(Guid Id, string Name, int DurationSeconds, int Seed, IReadOnlyList<ScenarioStepConfig> Steps);

public interface IScenarioQueries
{
    Task<ScenarioInfo?> GetAsync(Guid scenarioId, CancellationToken ct);
    Task<bool> ReferencesDeviceCodeAsync(string deviceCode, CancellationToken ct);
}

public interface ISimulationRunQueries
{
    Task<bool> IsDeviceInActiveRunAsync(Guid deviceId, CancellationToken ct);
}

public sealed record RunStatusNotification(
    Guid RunId, string Status, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, string? Error, SimulationCounters? Counters);

/// <summary>Implemented by the Monitoring module (SignalR); used by the Simulation module after a state change commits.</summary>
public interface IRunStatusNotifier
{
    Task RunStatusChangedAsync(RunStatusNotification notification, CancellationToken ct);
}

/// <summary>Each persistent module exposes its migrations and optional demo seed through this contract.</summary>
public interface IModuleDatabase
{
    string ModuleName { get; }
    /// <summary>Lower runs first (seed data depends on other modules' seed data).</summary>
    int Order { get; }
    Task MigrateAsync(CancellationToken ct);
    Task SeedDemoDataAsync(CancellationToken ct);
}

/// <summary>Fixed identifiers of the demo seed data so modules can reference each other's seed rows.</summary>
public static class DemoIds
{
    public static readonly Guid Factory = Guid.Parse("00000000-0000-0000-0000-00000000f001");
    public static readonly Guid Line = Guid.Parse("00000000-0000-0000-0000-00000000a001");
    public static readonly Guid Station1 = Guid.Parse("00000000-0000-0000-0000-00000000b001");
    public static readonly Guid Station2 = Guid.Parse("00000000-0000-0000-0000-00000000b002");
    public static readonly Guid Station3 = Guid.Parse("00000000-0000-0000-0000-00000000b003");
    public static readonly Guid CncTemplate = Guid.Parse("00000000-0000-0000-0000-00000000c001");
    public static readonly Guid PlcTemplate = Guid.Parse("00000000-0000-0000-0000-00000000c002");
    public static readonly Guid SensorTemplate = Guid.Parse("00000000-0000-0000-0000-00000000c003");
    public static readonly Guid CncTemplateV1 = Guid.Parse("00000000-0000-0000-0000-00000000d001");
    public static readonly Guid PlcTemplateV1 = Guid.Parse("00000000-0000-0000-0000-00000000d002");
    public static readonly Guid SensorTemplateV1 = Guid.Parse("00000000-0000-0000-0000-00000000d003");
    public static readonly Guid CncDevice = Guid.Parse("00000000-0000-0000-0000-00000000e001");
    public static readonly Guid PlcDevice = Guid.Parse("00000000-0000-0000-0000-00000000e002");
    public static readonly Guid SensorDevice = Guid.Parse("00000000-0000-0000-0000-00000000e003");
    public static readonly Guid Scenario = Guid.Parse("00000000-0000-0000-0000-000000005001");
}

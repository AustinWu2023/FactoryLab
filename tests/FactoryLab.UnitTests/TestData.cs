using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Templates;

namespace FactoryLab.UnitTests;

internal static class TestData
{
    public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static DeviceSimulationConfig Device(string code, DeviceType type = DeviceType.Cnc, int intervalMs = 1000,
        int cycleMs = 2000, int? target = null, int qos = 1) => new()
    {
        DeviceId = Guid.NewGuid(),
        DeviceCode = code,
        DeviceType = type,
        FactoryCode = "F1",
        LineCode = "L1",
        PublishIntervalMs = intervalMs,
        CycleTimeMs = cycleMs,
        PartsPerCycle = 1,
        TargetPartCount = target,
        Qos = qos,
        Fields = BuiltInTemplates.For(type),
    };

    public static SimulationConfigSnapshot Snapshot(int seed = 42, int durationSeconds = 10,
        IReadOnlyList<ScenarioStepConfig>? steps = null, params DeviceSimulationConfig[] devices) => new()
    {
        RunId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        Seed = seed,
        DurationSeconds = durationSeconds,
        Devices = devices.Length > 0 ? devices : [Device("CNC-001")],
        Steps = steps ?? [],
    };
}

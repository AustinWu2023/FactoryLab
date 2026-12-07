using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Engine;
using FactoryLab.Simulation.Core.Generators;

namespace FactoryLab.UnitTests.Simulation;

public class EngineTests
{
    private static List<SimulationOutput> RunAll(SimulationConfigSnapshot snapshot, DateTimeOffset? start = null)
    {
        var engine = new SimulationEngine(snapshot, start ?? TestData.Start);
        var outputs = new List<SimulationOutput>();
        // Advance in irregular chunks to prove results do not depend on how the caller slices time.
        foreach (var to in new long[] { 0, 250, 999, 3000, 3001, 7777, long.MaxValue }) outputs.AddRange(engine.AdvanceTo(to));
        outputs.AddRange(engine.Finish());
        return outputs;
    }

    private static string Serialize(IEnumerable<SimulationOutput> outputs) =>
        string.Join("\n", outputs.Select(o => $"{o.AtMs}|{o.DeviceIndex}|{o.Type}|{o.Topic}|{JsonSerializer.Serialize(o.Payload, FactoryLabJson.Options)}"));

    private static List<SimulationOutput> Telemetry(IEnumerable<SimulationOutput> outputs, string? device = null) =>
        outputs.Where(o => o.Type == SimulationOutputType.Publish && o.Kind == MessageKind.Telemetry && (device is null || o.Payload!.DeviceId == device)).ToList();

    [Fact]
    public void Same_seed_config_and_ticks_reproduce_identical_output()
    {
        var a = Serialize(RunAll(TestData.Snapshot(seed: 42, devices: [TestData.Device("CNC-001"), TestData.Device("SENSOR-001", DeviceType.Sensor)])));
        var b = Serialize(RunAll(TestData.Snapshot(seed: 42, devices: [TestData.Device("CNC-001"), TestData.Device("SENSOR-001", DeviceType.Sensor)])));
        Assert.Equal(a, b);
    }

    [Fact]
    public void Different_seed_changes_values()
    {
        var a = Serialize(Telemetry(RunAll(TestData.Snapshot(seed: 1))));
        var b = Serialize(Telemetry(RunAll(TestData.Snapshot(seed: 2))));
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Device_seed_derivation_is_stable_across_processes()
    {
        // Guards against accidentally changing the algorithm (that would break reproducibility of stored runs).
        Assert.Equal(DeterministicSeed.ForDevice(42, "CNC-001"), DeterministicSeed.ForDevice(42, "CNC-001"));
        Assert.NotEqual(DeterministicSeed.ForDevice(42, "CNC-001"), DeterministicSeed.ForDevice(42, "CNC-002"));
        // Golden value computed independently (Python FNV-1a over little-endian seed bytes + UTF-16 code units).
        Assert.Equal(1_017_058_077, DeterministicSeed.ForDevice(42, "CNC-001"));
    }

    [Fact]
    public void Telemetry_follows_publish_interval_topic_and_payload_contract()
    {
        var outputs = RunAll(TestData.Snapshot(durationSeconds: 10));
        var telemetry = Telemetry(outputs);
        Assert.Equal(10, telemetry.Count); // t = 0s..9s
        var first = telemetry[0];
        Assert.Equal("factory/F1/L1/CNC-001/telemetry", first.Topic);
        Assert.Equal(1, first.Qos);
        Assert.False(first.Retain);
        Assert.Equal(1, first.Payload!.SchemaVersion);
        Assert.Equal($"{TestData.Snapshot().RunId:N}:CNC-001:{first.Payload.Sequence}", first.Payload.MessageId);
        Assert.Equal(MachineState.Running, first.Payload.Status);
        Assert.Equal(TestData.Start, first.Payload.Timestamp);
        Assert.Contains("spindleSpeed", first.Payload.Data!.Keys);
        var sequences = outputs.Where(o => o.Payload is not null).Select(o => o.Payload!.Sequence).ToList();
        Assert.Equal(sequences.OrderBy(s => s), sequences); // monotonic per device
    }

    [Fact]
    public void Status_is_retained_and_final_status_reports_disconnected()
    {
        var outputs = RunAll(TestData.Snapshot(durationSeconds: 3));
        var statuses = outputs.Where(o => o.Kind == MessageKind.Status && o.Type == SimulationOutputType.Publish).ToList();
        Assert.All(statuses, s => Assert.True(s.Retain));
        Assert.Equal("Connected", statuses[0].Payload!.Connection);
        Assert.Equal("Disconnected", statuses[^1].Payload!.Connection);
        Assert.Equal(SimulationOutputType.Disconnect, outputs[^1].Type);
        Assert.True(outputs[^1].Graceful);
    }

    [Fact]
    public void Running_device_produces_parts_per_cycle_and_completes_at_target()
    {
        var engine = new SimulationEngine(TestData.Snapshot(durationSeconds: 20, devices: [TestData.Device("CNC-001", cycleMs: 2000, target: 3)]), TestData.Start);
        var outputs = engine.AdvanceTo(long.MaxValue);
        var device = engine.Devices[0];
        Assert.Equal(3, device.PartCount);
        Assert.Equal(MachineState.Completed, device.State);
        Assert.Equal(3, outputs.Count(o => o.Kind == MessageKind.Production));
        // Completed devices keep reporting but stop producing.
        Assert.Equal(3L, Telemetry(outputs)[^1].Payload!.Data!["partCount"]);
    }

    [Fact]
    public void Sensor_does_not_produce_parts()
    {
        var engine = new SimulationEngine(TestData.Snapshot(devices: [TestData.Device("SENSOR-001", DeviceType.Sensor)]), TestData.Start);
        var outputs = engine.AdvanceTo(long.MaxValue);
        Assert.DoesNotContain(outputs, o => o.Kind == MessageKind.Production);
    }

    [Fact]
    public void Engine_never_processes_beyond_duration()
    {
        var engine = new SimulationEngine(TestData.Snapshot(durationSeconds: 2), TestData.Start);
        engine.AdvanceTo(long.MaxValue);
        Assert.True(engine.ReachedEnd);
        Assert.Empty(engine.AdvanceTo(long.MaxValue));
        Assert.NotEmpty(engine.Finish());
        Assert.Empty(engine.Finish());
    }
}

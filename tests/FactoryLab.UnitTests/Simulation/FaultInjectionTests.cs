using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Engine;

namespace FactoryLab.UnitTests.Simulation;

public class FaultInjectionTests
{
    private static (SimulationEngine Engine, List<SimulationOutput> Outputs) Run(int duration, params ScenarioStepConfig[] steps)
    {
        var engine = new SimulationEngine(TestData.Snapshot(durationSeconds: duration, steps: steps,
            devices: [TestData.Device("CNC-001", cycleMs: 1000)]), TestData.Start);
        var outputs = engine.AdvanceTo(long.MaxValue).ToList();
        return (engine, outputs);
    }

    private static List<SimulationOutput> Telemetry(List<SimulationOutput> o) =>
        o.Where(x => x.Type == SimulationOutputType.Publish && x.Kind == MessageKind.Telemetry).ToList();

    private static ScenarioStepConfig Step(int at, ScenarioAction action, int? duration = null, int? count = null, string? field = null, double? magnitude = null) =>
        new() { AtSeconds = at, DeviceCode = "CNC-001", Action = action, DurationSeconds = duration, Count = count, Field = field, Magnitude = magnitude };

    [Fact]
    public void CounterReset_sets_part_count_to_zero_and_production_continues()
    {
        var (engine, outputs) = Run(10, Step(5, ScenarioAction.CounterReset));
        var reset = outputs.Single(o => o.Kind == MessageKind.Production && o.Payload!.Data!.ContainsKey("reset"));
        Assert.Equal(0L, reset.Payload!.Data!["partCount"]);
        Assert.Equal(4, engine.Devices[0].PartCount); // parts produced at 6..9s after reset
    }

    [Fact]
    public void Disconnect_drops_connection_abruptly_skips_telemetry_and_reconnects()
    {
        var (engine, outputs) = Run(10, Step(3, ScenarioAction.Disconnect, duration: 2));
        var disconnect = outputs.Single(o => o.Type == SimulationOutputType.Disconnect);
        Assert.False(disconnect.Graceful); // abrupt → broker publishes Last Will
        Assert.Equal(3000, disconnect.AtMs);
        Assert.Contains(outputs, o => o.Type == SimulationOutputType.Connect && o.AtMs == 5000);
        var telemetryTimes = Telemetry(outputs).Select(t => t.AtMs).ToList();
        Assert.DoesNotContain(3000, telemetryTimes);
        Assert.DoesNotContain(4000, telemetryTimes);
        Assert.Contains(5000, telemetryTimes);
        // Offline is not stopped processing: parts were still produced while disconnected.
        Assert.Equal(9, engine.Devices[0].PartCount);
    }

    [Fact]
    public void DuplicateMessage_emits_the_same_message_id_twice()
    {
        var (_, outputs) = Run(5, Step(2, ScenarioAction.DuplicateMessage));
        var telemetry = Telemetry(outputs);
        var dup = telemetry.GroupBy(t => t.Payload!.MessageId).Single(g => g.Count() > 1);
        Assert.Equal(2, dup.Count());
    }

    [Fact]
    public void DropMessages_skips_sequences_so_receivers_can_detect_gaps()
    {
        var (engine, outputs) = Run(8, Step(2, ScenarioAction.DropMessages, count: 2));
        Assert.Equal(6, Telemetry(outputs).Count);
        Assert.Equal(2, engine.InjectedDrops);
    }

    [Fact]
    public void OutOfOrder_reverses_a_bounded_window()
    {
        var (_, outputs) = Run(10, Step(2, ScenarioAction.OutOfOrder, count: 3));
        var seq = Telemetry(outputs).Select(t => t.Payload!.Sequence).ToList();
        var window = seq.Skip(2).Take(3).ToList();
        Assert.Equal(window.OrderByDescending(s => s), window);
        Assert.NotEqual(seq.OrderBy(s => s), seq);
    }

    [Fact]
    public void SensorSpike_adds_magnitude_for_duration()
    {
        var (_, outputs) = Run(6, Step(2, ScenarioAction.SensorSpike, duration: 2, field: "temperature", magnitude: 100));
        var temps = Telemetry(outputs).Select(t => Convert.ToDouble(t.Payload!.Data!["temperature"])).ToList();
        Assert.True(temps[2] > 130 && temps[3] > 130, "spiked samples exceed the clamp range");
        Assert.True(temps[1] < 50 && temps[4] < 50, "samples outside the window are normal");
    }

    [Fact]
    public void Fault_raises_alarm_and_stops_production_until_reset()
    {
        var (engine, outputs) = Run(10, Step(2, ScenarioAction.Fault), Step(6, ScenarioAction.Reset));
        Assert.Single(outputs, o => o.Kind == MessageKind.Alarm);
        Assert.Equal(MachineState.Running, engine.Devices[0].State);
        // Running 1..2s and 7..9s (after reset at 6s) → 2 + 3 parts.
        Assert.Equal(5, engine.Devices[0].PartCount);
    }

    [Fact]
    public void Steps_at_the_same_second_run_in_declaration_order_and_are_logged()
    {
        var (engine, _) = Run(5, Step(1, ScenarioAction.Reset), Step(1, ScenarioAction.Fault), Step(1, ScenarioAction.Reset));
        Assert.Equal([false, true, true], engine.StepLog.Select(s => s.Applied));
    }
}

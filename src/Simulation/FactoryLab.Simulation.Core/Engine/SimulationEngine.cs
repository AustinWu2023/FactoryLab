using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Validation;

namespace FactoryLab.Simulation.Core.Engine;

/// <summary>
/// Deterministic simulation of a whole run on virtual time with a fixed tick. It never reads a clock:
/// the caller decides how far virtual time advances (<see cref="AdvanceTo"/>).
/// </summary>
public sealed class SimulationEngine
{
    public const int TickMs = DeviceSettingsValidator.TickMs;

    private readonly DeviceSimulator[] _devices;
    private readonly Dictionary<string, DeviceSimulator> _byCode;
    private readonly IReadOnlyList<ScenarioStepConfig> _steps;
    private readonly List<StepExecution> _stepLog = [];
    private int _nextStep;
    private long _nextTickMs;
    private bool _finished;

    public SimulationEngine(SimulationConfigSnapshot snapshot, DateTimeOffset startTime)
    {
        Snapshot = snapshot;
        DurationMs = snapshot.DurationSeconds * 1000L;
        _devices = snapshot.Devices.Select((d, i) => new DeviceSimulator(i, d, snapshot.RunId, snapshot.Seed, startTime)).ToArray();
        _byCode = _devices.ToDictionary(d => d.Config.DeviceCode, StringComparer.Ordinal);
        _steps = ScenarioValidator.Order(snapshot.Steps);
    }

    public SimulationConfigSnapshot Snapshot { get; }
    public long DurationMs { get; }
    public IReadOnlyList<DeviceSimulator> Devices => _devices;
    public IReadOnlyList<StepExecution> StepLog => _stepLog;
    /// <summary>Virtual time already processed (exclusive upper bound of processed ticks).</summary>
    public long ProcessedUntilMs => _nextTickMs;
    public bool ReachedEnd => _nextTickMs >= DurationMs;
    public long InjectedDrops => _devices.Sum(d => d.InjectedDrops);
    public long InjectedDuplicates => _devices.Sum(d => d.InjectedDuplicates);

    /// <summary>Processes every tick t with t ≤ <paramref name="virtualMs"/> and t &lt; duration.</summary>
    public IReadOnlyList<SimulationOutput> AdvanceTo(long virtualMs)
    {
        var outputs = new List<SimulationOutput>();
        if (_finished) return outputs;
        while (_nextTickMs <= virtualMs && _nextTickMs < DurationMs)
        {
            ProcessTick(_nextTickMs, outputs);
            _nextTickMs += TickMs;
        }
        return outputs;
    }

    /// <summary>Ends the run: flushes buffers, publishes final retained status and disconnects every device.</summary>
    public IReadOnlyList<SimulationOutput> Finish()
    {
        var outputs = new List<SimulationOutput>();
        if (_finished) return outputs;
        _finished = true;
        var at = Math.Min(_nextTickMs, DurationMs);
        foreach (var device in _devices) device.Finish(at, outputs);
        return outputs;
    }

    private void ProcessTick(long t, List<SimulationOutput> outputs)
    {
        if (t == 0)
            foreach (var device in _devices) device.Initialize(outputs);
        else
            foreach (var device in _devices) device.AdvanceProduction(t, TickMs, outputs);

        while (_nextStep < _steps.Count && _steps[_nextStep].AtSeconds * 1000L <= t)
        {
            var step = _steps[_nextStep++];
            _stepLog.Add(_byCode.TryGetValue(step.DeviceCode, out var target)
                ? target.ApplyStep(step, t, outputs)
                : new StepExecution(t, step, false, "device not in run"));
        }

        foreach (var device in _devices) device.Publish(t, outputs);
    }
}

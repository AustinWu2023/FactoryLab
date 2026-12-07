using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Generators;
using FactoryLab.Simulation.Core.Machine;
using FactoryLab.Simulation.Core.Validation;

namespace FactoryLab.Simulation.Core.Engine;

/// <summary>
/// Simulates one virtual device on virtual time. Pure and single-threaded: identical inputs (config, seed,
/// engine version, tick sequence) produce identical outputs.
/// </summary>
public sealed class DeviceSimulator
{
    public const int HeartbeatIntervalMs = 5_000;

    private readonly int _index;
    private readonly string _runId;
    private readonly DateTimeOffset _startTime;
    private readonly Random _random;
    private readonly FieldSampler[] _samplers;
    private readonly string _baseTopic;
    private readonly MachineStateMachine _machine = new();
    private readonly List<(string Field, double Magnitude, long UntilMs)> _spikes = [];
    private readonly List<SimulationOutput> _outOfOrderBuffer = [];
    private readonly bool _producesParts;

    private long _sequence;
    private long _tick;
    private long _runningAccumMs;
    private long _nextPublishAtMs;
    private long _nextHeartbeatAtMs;
    private long _reconnectAtMs = -1;
    private int _dropRemaining;
    private bool _duplicatePending;
    private int _outOfOrderWindow;

    public DeviceSimulator(int index, DeviceSimulationConfig config, Guid runId, int runSeed, DateTimeOffset startTime)
    {
        _index = index;
        Config = config;
        _runId = runId.ToString("N");
        _startTime = startTime;
        _random = DeterministicSeed.CreateRandom(runSeed, config.DeviceCode);
        _samplers = config.Fields.Select(f => new FieldSampler(f)).ToArray();
        _baseTopic = TopicTemplate.BuildBase(config.TopicTemplate, config.FactoryCode, config.LineCode, config.DeviceCode);
        _producesParts = config.DeviceType != DeviceType.Sensor && config.PartsPerCycle > 0;
    }

    public DeviceSimulationConfig Config { get; }
    public MachineState State => _machine.State;
    public bool Connected { get; private set; }
    public long PartCount { get; private set; }
    public long Sequence => _sequence;
    public long InjectedDrops { get; private set; }
    public long InjectedDuplicates { get; private set; }

    public string Topic(MessageKind kind) => $"{_baseTopic}/{TopicTemplate.Suffix(kind)}";

    public void Initialize(List<SimulationOutput> outputs)
    {
        Connect(0, outputs);
        _machine.TryFire(MachineTrigger.Start);
        EmitStatus(0, outputs);
    }

    /// <summary>Advances processing (production) by one tick ending at <paramref name="atMs"/>.</summary>
    public void AdvanceProduction(long atMs, int tickMs, List<SimulationOutput> outputs)
    {
        if (!_producesParts || _machine.State != MachineState.Running) return;
        _runningAccumMs += tickMs;
        while (_runningAccumMs >= Config.CycleTimeMs && _machine.State == MachineState.Running)
        {
            _runningAccumMs -= Config.CycleTimeMs;
            PartCount += Config.PartsPerCycle;
            Emit(MessageKind.Production, atMs, outputs, new Dictionary<string, object?>
            {
                ["partCount"] = PartCount,
                ["increment"] = Config.PartsPerCycle,
            });
            if (Config.TargetPartCount is { } target && PartCount >= target && _machine.TryFire(MachineTrigger.TargetReached))
                EmitStatus(atMs, outputs);
        }
    }

    public StepExecution ApplyStep(ScenarioStepConfig step, long atMs, List<SimulationOutput> outputs)
    {
        switch (step.Action)
        {
            case ScenarioAction.CounterReset:
                PartCount = 0;
                _runningAccumMs = 0;
                Emit(MessageKind.Production, atMs, outputs, new Dictionary<string, object?> { ["partCount"] = 0L, ["reset"] = true });
                return new(atMs, step, true, "partCount reset to 0");

            case ScenarioAction.Disconnect:
                if (!Connected) return new(atMs, step, false, "already disconnected");
                FlushOutOfOrder(outputs);
                Connected = false;
                _reconnectAtMs = atMs + (step.DurationSeconds ?? 5) * 1000L;
                outputs.Add(new SimulationOutput(atMs, _index, SimulationOutputType.Disconnect, Graceful: false));
                return new(atMs, step, true, $"offline until {_reconnectAtMs} ms");

            case ScenarioAction.DuplicateMessage:
                _duplicatePending = true;
                return new(atMs, step, true, "next telemetry duplicated");

            case ScenarioAction.DropMessages:
                _dropRemaining += step.Count ?? 1;
                return new(atMs, step, true, $"drop next {step.Count ?? 1} telemetry");

            case ScenarioAction.OutOfOrder:
                _outOfOrderWindow = Math.Clamp(step.Count ?? 3, 2, ScenarioValidator.MaxOutOfOrderWindow);
                return new(atMs, step, true, $"reverse next {_outOfOrderWindow} telemetry");

            case ScenarioAction.SensorSpike:
                if (_samplers.All(s => s.Field.Name != step.Field)) return new(atMs, step, false, $"field '{step.Field}' not found");
                _spikes.Add((step.Field!, step.Magnitude ?? 0, atMs + (step.DurationSeconds ?? 1) * 1000L));
                return new(atMs, step, true, $"spike {step.Field} += {step.Magnitude}");

            case ScenarioAction.Fault:
                if (!_machine.TryFire(MachineTrigger.Fault)) return new(atMs, step, false, $"cannot fault from {State}");
                EmitStatus(atMs, outputs);
                Emit(MessageKind.Alarm, atMs, outputs, new Dictionary<string, object?>
                {
                    ["alarmCode"] = "INJECTED_FAULT",
                    ["severity"] = "High",
                    ["message"] = "Fault injected by scenario",
                });
                return new(atMs, step, true, "Running -> Alarm");

            case ScenarioAction.Reset:
                if (!_machine.TryFire(MachineTrigger.Reset)) return new(atMs, step, false, $"cannot reset from {State}");
                _machine.TryFire(MachineTrigger.Start);
                EmitStatus(atMs, outputs);
                return new(atMs, step, true, "reset and resumed");

            case ScenarioAction.Maintain:
                _machine.TryFire(MachineTrigger.Pause);
                if (!_machine.TryFire(MachineTrigger.Maintain)) return new(atMs, step, false, $"cannot maintain from {State}");
                EmitStatus(atMs, outputs);
                return new(atMs, step, true, "-> Maintenance");

            case ScenarioAction.Finish:
                if (!_machine.TryFire(MachineTrigger.Finish)) return new(atMs, step, false, $"cannot finish from {State}");
                _machine.TryFire(MachineTrigger.Start);
                EmitStatus(atMs, outputs);
                return new(atMs, step, true, "maintenance finished, resumed");

            default:
                return new(atMs, step, false, "unsupported action");
        }
    }

    /// <summary>Publishes due messages at <paramref name="atMs"/>.</summary>
    public void Publish(long atMs, List<SimulationOutput> outputs)
    {
        if (!Connected && _reconnectAtMs >= 0 && atMs >= _reconnectAtMs)
        {
            _reconnectAtMs = -1;
            Connect(atMs, outputs);
            EmitStatus(atMs, outputs);
        }
        _spikes.RemoveAll(s => atMs >= s.UntilMs);

        if (atMs >= _nextPublishAtMs)
        {
            _nextPublishAtMs += Config.PublishIntervalMs;
            // Offline devices keep processing but cannot send; samples are not generated so sequences stay contiguous.
            if (Connected) PublishTelemetry(atMs, outputs);
        }
        if (Connected && atMs >= _nextHeartbeatAtMs)
        {
            _nextHeartbeatAtMs = atMs + HeartbeatIntervalMs;
            Emit(MessageKind.Heartbeat, atMs, outputs, null);
        }
    }

    public void Finish(long atMs, List<SimulationOutput> outputs)
    {
        FlushOutOfOrder(outputs);
        if (!Connected) return;
        Connected = false;
        Emit(MessageKind.Status, atMs, outputs, null, retain: true, connection: ConnectionState.Disconnected, force: true);
        outputs.Add(new SimulationOutput(atMs, _index, SimulationOutputType.Disconnect, Graceful: true));
    }

    private void PublishTelemetry(long atMs, List<SimulationOutput> outputs)
    {
        var context = new GeneratorContext(_tick++, TimeSpan.FromMilliseconds(atMs), _machine.State, PartCount, _random);
        var data = new Dictionary<string, object?>(_samplers.Length);
        foreach (var sampler in _samplers)
        {
            double spike = 0;
            foreach (var s in _spikes) if (s.Field == sampler.Field.Name) spike += s.Magnitude;
            data[sampler.Field.Name] = sampler.Sample(context, spike);
        }

        var message = Build(MessageKind.Telemetry, atMs, data, retain: false, connection: null);
        if (_dropRemaining > 0)
        {
            _dropRemaining--;
            InjectedDrops++;
            return;
        }
        if (_outOfOrderWindow > 0)
        {
            _outOfOrderBuffer.Add(message);
            if (_outOfOrderBuffer.Count >= _outOfOrderWindow) FlushOutOfOrder(outputs);
            return;
        }
        outputs.Add(message);
        if (_duplicatePending)
        {
            _duplicatePending = false;
            InjectedDuplicates++;
            outputs.Add(message);
        }
    }

    private void FlushOutOfOrder(List<SimulationOutput> outputs)
    {
        if (_outOfOrderBuffer.Count == 0) { _outOfOrderWindow = 0; return; }
        for (var i = _outOfOrderBuffer.Count - 1; i >= 0; i--) outputs.Add(_outOfOrderBuffer[i]);
        _outOfOrderBuffer.Clear();
        _outOfOrderWindow = 0;
    }

    private void Connect(long atMs, List<SimulationOutput> outputs)
    {
        Connected = true;
        outputs.Add(new SimulationOutput(atMs, _index, SimulationOutputType.Connect));
    }

    private void EmitStatus(long atMs, List<SimulationOutput> outputs) =>
        Emit(MessageKind.Status, atMs, outputs, null, retain: true, connection: ConnectionState.Connected);

    private void Emit(MessageKind kind, long atMs, List<SimulationOutput> outputs, IReadOnlyDictionary<string, object?>? data,
        bool retain = false, ConnectionState? connection = null, bool force = false)
    {
        if (!Connected && !force) return;
        outputs.Add(Build(kind, atMs, data, retain, connection));
    }

    private SimulationOutput Build(MessageKind kind, long atMs, IReadOnlyDictionary<string, object?>? data, bool retain, ConnectionState? connection)
    {
        var sequence = ++_sequence;
        var payload = new DevicePayload
        {
            MessageId = $"{_runId}:{Config.DeviceCode}:{sequence}",
            RunId = _runId,
            DeviceId = Config.DeviceCode,
            Timestamp = _startTime.AddMilliseconds(atMs),
            Sequence = sequence,
            Status = _machine.State,
            Connection = connection?.ToString(),
            Data = data,
        };
        return new SimulationOutput(atMs, _index, SimulationOutputType.Publish, kind, Topic(kind), payload, Config.Qos, retain);
    }
}

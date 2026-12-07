using FactoryLab.Contracts.Messaging;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Infrastructure.Messaging.Amqp;
using FactoryLab.Simulation.Core.Runtime;
using FactoryLab.Simulation.Core.Validation;
using Microsoft.Extensions.Options;

namespace FactoryLab.Simulation.Worker;

/// <summary>
/// Owns the (single, MVP) active run. Start is idempotent per runId inside this process; expired, invalid or
/// concurrent starts are rejected with SimulationFailed. State is in memory only: after a Worker restart runs are
/// not resumed (the API marks them Interrupted on heartbeat timeout).
/// </summary>
public sealed class SimulationRunManager(
    IDeviceConnectionFactory connections, IAmqpPublisher publisher, TimeProvider time, IOptions<WorkerOptions> options,
    ILogger<SimulationRunManager> logger) : IHostedService
{
    private const int RecentRunsCapacity = 1000;

    private readonly object _gate = new();
    private readonly LinkedList<Guid> _recentOrder = new();
    private readonly HashSet<Guid> _recent = [];
    private ActiveRun? _active;

    private sealed class ActiveRun(Guid runId, CancellationTokenSource stop)
    {
        public Guid RunId { get; } = runId;
        public CancellationTokenSource Stop { get; } = stop;
        public Task Execution { get; set; } = Task.CompletedTask;
    }

    public Guid? ActiveRunId { get { lock (_gate) return _active?.RunId; } }

    public async Task HandleStartAsync(StartSimulationCommand command, CancellationToken ct)
    {
        var runId = command.RunId;
        lock (_gate)
        {
            if (_active?.RunId == runId)
            {
                logger.LogInformation("Duplicate StartSimulation for active run {RunId}; re-announcing", runId);
            }
            else if (_recent.Contains(runId))
            {
                logger.LogInformation("StartSimulation for finished run {RunId} ignored", runId);
                return;
            }
        }
        if (ActiveRunId == runId)
        {
            await PublishStartedAsync(runId, command.Config.Devices.Count, ct);
            return;
        }

        var now = time.GetUtcNow();
        if (command.ExpiresAt < now)
        {
            Remember(runId);
            await PublishAsync(MessageTypes.SimulationFailed, runId, new SimulationFailed(runId, now, $"StartSimulation command expired at {command.ExpiresAt:O}.", null), "failed", ct);
            return;
        }
        if (command.Config.RunId != runId)
        {
            Remember(runId);
            await PublishAsync(MessageTypes.SimulationFailed, runId, new SimulationFailed(runId, now, "Snapshot runId mismatch.", null), "failed", ct);
            return;
        }
        var errors = SnapshotValidator.Validate(command.Config, options.Value.MaxDevices);
        if (!errors.IsValid)
        {
            Remember(runId);
            await PublishAsync(MessageTypes.SimulationFailed, runId, new SimulationFailed(runId, now, $"Invalid snapshot: {errors}", null), "failed", ct);
            return;
        }

        ActiveRun? run = null;
        Guid? busyWith = null;
        lock (_gate)
        {
            if (_active is not null) busyWith = _active.RunId;
            else _active = run = new ActiveRun(runId, new CancellationTokenSource());
        }
        if (run is null)
        {
            Remember(runId);
            await PublishAsync(MessageTypes.SimulationFailed, runId,
                new SimulationFailed(runId, now, $"Worker is busy with run {busyWith} (max 1 active run).", null), "failed", ct);
            return;
        }

        try
        {
            await PublishStartedAsync(runId, command.Config.Devices.Count, ct);
        }
        catch
        {
            lock (_gate) if (ReferenceEquals(_active, run)) _active = null; // let the redelivered command retry
            throw;
        }
        run.Execution = Task.Run(() => ExecuteAsync(command.Config, run.Stop.Token), CancellationToken.None);
    }

    public async Task HandleStopAsync(StopSimulationCommand command, CancellationToken ct)
    {
        ActiveRun? active;
        lock (_gate) active = _active?.RunId == command.RunId ? _active : null;
        if (active is not null)
        {
            logger.LogInformation("Stopping run {RunId}: {Reason}", command.RunId, command.Reason);
            await active.Stop.CancelAsync();
            return;
        }
        bool known;
        lock (_gate) known = _recent.Contains(command.RunId);
        if (known) return; // terminal event already published
        // Never started here (e.g. start rejected or not yet delivered): report Stopped so the API can settle, and
        // remember the run so a late StartSimulation is ignored.
        Remember(command.RunId);
        await PublishAsync(MessageTypes.SimulationStopped, command.RunId,
            new SimulationStopped(command.RunId, time.GetUtcNow(), new SimulationCounters(0, 0, 0, 0, 0), "Stopped before start"), "stopped", ct);
    }

    private async Task ExecuteAsync(SimulationConfigSnapshot config, CancellationToken stopToken)
    {
        var runId = config.RunId;
        var progressNo = 0;
        SimulationRunResult? result = null;
        try
        {
            var runner = new SimulationRunner(config, connections, time, logger,
                new SimulationRunnerOptions { QueueCapacity = options.Value.QueueCapacity },
                (progress, ct) => PublishAsync(MessageTypes.SimulationProgress, runId, progress, $"progress:{++progressNo}", ct));
            result = await runner.RunAsync(stopToken);
            foreach (var step in result.StepLog)
                logger.LogInformation("Run {RunId} step @{At}ms {Action} {Device}: applied={Applied} ({Note})",
                    runId, step.AtMs, step.Step.Action, step.Step.DeviceCode, step.Applied, step.Note);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Run {RunId} crashed", runId);
            result = new SimulationRunResult(SimulationOutcome.Failed, new SimulationCounters(0, 0, 0, 0, 0), [], ex.Message);
        }
        finally
        {
            lock (_gate)
            {
                if (_active?.RunId == runId) _active = null;
            }
            Remember(runId);
        }

        var now = time.GetUtcNow();
        try
        {
            switch (result.Outcome)
            {
                case SimulationOutcome.Completed:
                    await PublishAsync(MessageTypes.SimulationCompleted, runId, new SimulationCompleted(runId, now, result.Counters), "completed", CancellationToken.None);
                    break;
                case SimulationOutcome.Stopped:
                    await PublishAsync(MessageTypes.SimulationStopped, runId, new SimulationStopped(runId, now, result.Counters, "Stopped"), "stopped", CancellationToken.None);
                    break;
                default:
                    await PublishAsync(MessageTypes.SimulationFailed, runId, new SimulationFailed(runId, now, result.Error ?? "Unknown error", result.Counters), "failed", CancellationToken.None);
                    break;
            }
            logger.LogInformation("Run {RunId} finished: {Outcome} {@Counters}", runId, result.Outcome, result.Counters);
        }
        catch (Exception ex)
        {
            // The API will mark the run Interrupted after the heartbeat timeout.
            logger.LogError(ex, "Could not publish the terminal event of run {RunId}", runId);
        }
    }

    private Task PublishStartedAsync(Guid runId, int deviceCount, CancellationToken ct) =>
        PublishAsync(MessageTypes.SimulationStarted, runId,
            new SimulationStarted(runId, options.Value.WorkerId, time.GetUtcNow(), deviceCount), "started", ct);

    /// <summary>Lifecycle events use deterministic message ids so re-sends are de-duplicated by the API inbox.</summary>
    private Task PublishAsync<T>(string type, Guid runId, T payload, string suffix, CancellationToken ct) =>
        publisher.PublishAsync(AmqpTopology.EventsExchange, AmqpTopology.EventRoutingKey(type),
            MessageEnvelope.Create(type, runId, payload, time.GetUtcNow(), messageId: $"{runId:N}:{suffix}"), ct);

    private void Remember(Guid runId)
    {
        lock (_gate)
        {
            if (!_recent.Add(runId)) return;
            _recentOrder.AddLast(runId);
            while (_recentOrder.Count > RecentRunsCapacity)
            {
                _recent.Remove(_recentOrder.First!.Value);
                _recentOrder.RemoveFirst();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Graceful shutdown: stop the active run and wait (bounded) for its terminal event.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        ActiveRun? active;
        lock (_gate) active = _active;
        if (active is null) return;
        logger.LogInformation("Worker shutting down; stopping run {RunId}", active.RunId);
        await active.Stop.CancelAsync();
        await Task.WhenAny(active.Execution, Task.Delay(TimeSpan.FromSeconds(options.Value.ShutdownStopTimeoutSeconds), cancellationToken));
    }
}

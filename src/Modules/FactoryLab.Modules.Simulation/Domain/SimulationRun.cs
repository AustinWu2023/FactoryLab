using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Modules.Simulation.Domain;

/// <summary>
/// Run lifecycle. The API never marks a run Running on its own: only Worker lifecycle events move it forward.
/// Terminal states are final; late events (progress, duplicates, out-of-order) never overwrite them.
/// </summary>
internal static class RunStateMachine
{
    public static bool IsTerminal(SimulationRunStatus s) =>
        s is SimulationRunStatus.Completed or SimulationRunStatus.Stopped or SimulationRunStatus.Failed or SimulationRunStatus.Interrupted;

    public static bool IsActive(SimulationRunStatus s) => !IsTerminal(s);

    private static readonly HashSet<(SimulationRunStatus, SimulationRunStatus)> Allowed =
    [
        (SimulationRunStatus.Pending, SimulationRunStatus.Running),
        (SimulationRunStatus.Pending, SimulationRunStatus.Stopping),
        (SimulationRunStatus.Pending, SimulationRunStatus.Stopped),
        (SimulationRunStatus.Pending, SimulationRunStatus.Failed),
        (SimulationRunStatus.Pending, SimulationRunStatus.Interrupted),
        (SimulationRunStatus.Running, SimulationRunStatus.Stopping),
        (SimulationRunStatus.Running, SimulationRunStatus.Completed),
        (SimulationRunStatus.Running, SimulationRunStatus.Stopped),
        (SimulationRunStatus.Running, SimulationRunStatus.Failed),
        (SimulationRunStatus.Running, SimulationRunStatus.Interrupted),
        (SimulationRunStatus.Stopping, SimulationRunStatus.Stopped),
        (SimulationRunStatus.Stopping, SimulationRunStatus.Completed),
        (SimulationRunStatus.Stopping, SimulationRunStatus.Failed),
        (SimulationRunStatus.Stopping, SimulationRunStatus.Interrupted),
    ];

    public static bool CanTransition(SimulationRunStatus from, SimulationRunStatus to) => Allowed.Contains((from, to));
}

internal sealed class SimulationRun
{
    public Guid Id { get; set; }
    public SimulationRunStatus Status { get; private set; } = SimulationRunStatus.Pending;
    /// <summary>1 while the run is active, null when terminal. A unique index enforces "at most one active run".</summary>
    public int? ActiveSlot { get; private set; } = 1;
    public Guid? ScenarioId { get; set; }
    public int Seed { get; set; }
    public int DurationSeconds { get; set; }
    public int DeviceCount { get; set; }
    public List<Guid> DeviceIds { get; set; } = [];
    /// <summary>Immutable configuration snapshot (JSONB) sent to the Worker.</summary>
    public string ConfigSnapshot { get; set; } = "{}";
    public string? IdempotencyKey { get; set; }
    public string? RequestHash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public DateTimeOffset? StopRequestedAt { get; private set; }
    public DateTimeOffset? LastHeartbeatAt { get; private set; }
    public string? WorkerId { get; private set; }
    public string? Error { get; private set; }
    public long Published { get; private set; }
    public long Failed { get; private set; }
    public long Dropped { get; private set; }
    public long QueueFullDropped { get; private set; }
    public long Duplicated { get; private set; }
    /// <summary>Optimistic concurrency token, incremented on every change.</summary>
    public int Version { get; private set; }

    public SimulationCounters Counters => new(Published, Failed, Dropped, QueueFullDropped, Duplicated);

    private bool TransitionTo(SimulationRunStatus next)
    {
        if (!RunStateMachine.CanTransition(Status, next)) return false;
        Status = next;
        if (RunStateMachine.IsTerminal(next)) ActiveSlot = null;
        Version++;
        return true;
    }

    /// <returns>true when the status changed.</returns>
    public bool MarkStarted(string workerId, DateTimeOffset startedAt, DateTimeOffset now)
    {
        if (RunStateMachine.IsTerminal(Status)) return false;
        StartedAt ??= startedAt;
        WorkerId = workerId;
        LastHeartbeatAt = now;
        Version++;
        // Pending → Running. If a stop was already requested (Pending → Stopping race), stay Stopping.
        return Status == SimulationRunStatus.Pending && TransitionTo(SimulationRunStatus.Running);
    }

    public bool RequestStop(DateTimeOffset now)
    {
        if (Status == SimulationRunStatus.Stopping) return false;
        if (!TransitionTo(SimulationRunStatus.Stopping)) return false;
        StopRequestedAt = now;
        return true;
    }

    public bool ApplyProgress(SimulationCounters counters, DateTimeOffset now)
    {
        if (Status is not (SimulationRunStatus.Running or SimulationRunStatus.Stopping)) return false;
        SetCounters(counters);
        LastHeartbeatAt = now;
        Version++;
        return true;
    }

    public void Heartbeat(DateTimeOffset now)
    {
        if (RunStateMachine.IsTerminal(Status)) return;
        LastHeartbeatAt = now;
        Version++;
    }

    public bool Finish(SimulationRunStatus terminal, DateTimeOffset endedAt, SimulationCounters? counters, string? error)
    {
        if (!RunStateMachine.IsTerminal(terminal)) throw new ArgumentException("Not a terminal state.", nameof(terminal));
        if (!TransitionTo(terminal)) return false;
        EndedAt = endedAt;
        Error = error;
        if (counters is not null) SetCounters(counters);
        return true;
    }

    private void SetCounters(SimulationCounters c)
    {
        Published = c.Published;
        Failed = c.Failed;
        Dropped = c.Dropped;
        QueueFullDropped = c.QueueFullDropped;
        Duplicated = c.Duplicated;
    }

    public SimulationRunDto ToDto() => new(Id, Status, ScenarioId, Seed, DurationSeconds, DeviceCount, CreatedAt, StartedAt, EndedAt,
        LastHeartbeatAt, Error, Counters);
}

internal sealed class OutboxMessage
{
    public Guid Id { get; set; }
    public Guid RunId { get; set; }
    public string MessageId { get; set; } = "";
    public string Type { get; set; } = "";
    public string Exchange { get; set; } = "";
    public string RoutingKey { get; set; } = "";
    /// <summary>Serialized MessageEnvelope (JSONB).</summary>
    public string Payload { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset? DispatchedAt { get; set; }
    public DateTimeOffset? FailedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

internal sealed class InboxMessage
{
    public string MessageId { get; set; } = "";
    public string Consumer { get; set; } = "";
    public string Type { get; set; } = "";
    public DateTimeOffset ProcessedAt { get; set; }
}

namespace FactoryLab.Contracts.Simulation;

public sealed record StartSimulationCommand(Guid RunId, SimulationConfigSnapshot Config, DateTimeOffset ExpiresAt);

public sealed record StopSimulationCommand(Guid RunId, string? Reason);

public sealed record SimulationStarted(Guid RunId, string WorkerId, DateTimeOffset StartedAt, int DeviceCount);

public sealed record SimulationCounters(long Published, long Failed, long Dropped, long QueueFullDropped, long Duplicated);

public sealed record SimulationProgress(Guid RunId, double ElapsedSeconds, SimulationCounters Counters);

public sealed record SimulationCompleted(Guid RunId, DateTimeOffset EndedAt, SimulationCounters Counters);

public sealed record SimulationStopped(Guid RunId, DateTimeOffset EndedAt, SimulationCounters Counters, string? Reason);

public sealed record SimulationFailed(Guid RunId, DateTimeOffset EndedAt, string Error, SimulationCounters? Counters);

public sealed record WorkerHeartbeat(string WorkerId, Guid? ActiveRunId, DateTimeOffset Timestamp);

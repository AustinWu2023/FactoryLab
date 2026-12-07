using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Modules.Simulation;

public sealed class SimulationOptions
{
    public const string Section = "Simulation";
    public int DefaultDurationSeconds { get; set; } = 60;
    public int MaxDevices { get; set; } = SimulationLimits.MaxDevices;
    /// <summary>Running/Stopping runs without a heartbeat for this long become Interrupted.</summary>
    public int HeartbeatTimeoutSeconds { get; set; } = 30;
    /// <summary>Pending runs not started by a Worker within this time become Interrupted; the start command expires at the same time.</summary>
    public int PendingTimeoutSeconds { get; set; } = 60;
    public int OutboxMaxAttempts { get; set; } = 10;
    public int OutboxBatchSize { get; set; } = 50;
    public int SupervisorIntervalSeconds { get; set; } = 5;
}

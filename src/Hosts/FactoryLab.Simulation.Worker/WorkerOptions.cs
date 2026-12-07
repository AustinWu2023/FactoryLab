namespace FactoryLab.Simulation.Worker;

public sealed class WorkerOptions
{
    public const string Section = "Worker";
    public string WorkerId { get; set; } = $"{Environment.MachineName}-{Environment.ProcessId}";
    public int HeartbeatIntervalSeconds { get; set; } = 5;
    public int MaxDevices { get; set; } = FactoryLab.Contracts.Simulation.SimulationLimits.MaxDevices;
    public int QueueCapacity { get; set; } = 10_000;
    public int ShutdownStopTimeoutSeconds { get; set; } = 10;
}

using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Engine;

public enum SimulationOutputType { Publish, Connect, Disconnect }

/// <summary>One deterministic engine output. <see cref="DeviceIndex"/> is the device position in the snapshot.</summary>
public sealed record SimulationOutput(
    long AtMs,
    int DeviceIndex,
    SimulationOutputType Type,
    MessageKind Kind = MessageKind.Telemetry,
    string? Topic = null,
    DevicePayload? Payload = null,
    int Qos = 1,
    bool Retain = false,
    bool Graceful = true);

/// <summary>Expected vs. actual record of a scenario step, kept for reproduction and regression checks.</summary>
public sealed record StepExecution(long AtMs, ScenarioStepConfig Step, bool Applied, string Note);

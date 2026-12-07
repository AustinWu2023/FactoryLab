using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Machine;

public enum MachineTrigger { Start, Pause, Fault, Reset, Maintain, Finish, TargetReached }

/// <summary>Processing state machine (connection state is tracked separately; Offline ≠ stopped processing).</summary>
public sealed class MachineStateMachine(MachineState initial = MachineState.Idle)
{
    private static readonly Dictionary<(MachineState, MachineTrigger), MachineState> Transitions = new()
    {
        [(MachineState.Idle, MachineTrigger.Start)] = MachineState.Running,
        [(MachineState.Running, MachineTrigger.Pause)] = MachineState.Idle,
        [(MachineState.Running, MachineTrigger.Fault)] = MachineState.Alarm,
        [(MachineState.Alarm, MachineTrigger.Reset)] = MachineState.Idle,
        [(MachineState.Idle, MachineTrigger.Maintain)] = MachineState.Maintenance,
        [(MachineState.Maintenance, MachineTrigger.Finish)] = MachineState.Idle,
        [(MachineState.Running, MachineTrigger.TargetReached)] = MachineState.Completed,
        [(MachineState.Completed, MachineTrigger.Reset)] = MachineState.Idle,
    };

    public MachineState State { get; private set; } = initial;

    public bool CanFire(MachineTrigger trigger) => Transitions.ContainsKey((State, trigger));

    public bool TryFire(MachineTrigger trigger)
    {
        if (!Transitions.TryGetValue((State, trigger), out var next)) return false;
        State = next;
        return true;
    }
}

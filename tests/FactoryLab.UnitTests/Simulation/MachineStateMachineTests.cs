using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Machine;

namespace FactoryLab.UnitTests.Simulation;

public class MachineStateMachineTests
{
    [Theory]
    [InlineData(MachineState.Idle, MachineTrigger.Start, MachineState.Running)]
    [InlineData(MachineState.Running, MachineTrigger.Pause, MachineState.Idle)]
    [InlineData(MachineState.Running, MachineTrigger.Fault, MachineState.Alarm)]
    [InlineData(MachineState.Alarm, MachineTrigger.Reset, MachineState.Idle)]
    [InlineData(MachineState.Idle, MachineTrigger.Maintain, MachineState.Maintenance)]
    [InlineData(MachineState.Maintenance, MachineTrigger.Finish, MachineState.Idle)]
    [InlineData(MachineState.Running, MachineTrigger.TargetReached, MachineState.Completed)]
    [InlineData(MachineState.Completed, MachineTrigger.Reset, MachineState.Idle)]
    public void Allowed_transitions(MachineState from, MachineTrigger trigger, MachineState to)
    {
        var sm = new MachineStateMachine(from);
        Assert.True(sm.TryFire(trigger));
        Assert.Equal(to, sm.State);
    }

    [Theory]
    [InlineData(MachineState.Idle, MachineTrigger.Fault)]
    [InlineData(MachineState.Alarm, MachineTrigger.Start)]
    [InlineData(MachineState.Maintenance, MachineTrigger.Start)]
    [InlineData(MachineState.Completed, MachineTrigger.Start)]
    [InlineData(MachineState.Running, MachineTrigger.Maintain)]
    public void Invalid_transitions_are_rejected_without_changing_state(MachineState from, MachineTrigger trigger)
    {
        var sm = new MachineStateMachine(from);
        Assert.False(sm.TryFire(trigger));
        Assert.Equal(from, sm.State);
    }
}

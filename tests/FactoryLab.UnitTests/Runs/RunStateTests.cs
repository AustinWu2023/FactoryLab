using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Modules.Simulation.Domain;
using FactoryLab.Modules.Simulation.Features;

namespace FactoryLab.UnitTests.Runs;

public class RunStateTests
{
    private static readonly DateTimeOffset Now = TestData.Start;
    private static readonly SimulationCounters Counters = new(10, 0, 0, 0, 0);

    [Fact]
    public void Worker_events_drive_the_lifecycle()
    {
        var run = new SimulationRun { Id = Guid.NewGuid(), CreatedAt = Now };
        Assert.Equal(SimulationRunStatus.Pending, run.Status);
        Assert.Equal(1, run.ActiveSlot);
        Assert.True(run.MarkStarted("w1", Now, Now));
        Assert.Equal(SimulationRunStatus.Running, run.Status);
        Assert.True(run.ApplyProgress(Counters, Now));
        Assert.True(run.Finish(SimulationRunStatus.Completed, Now, Counters, null));
        Assert.Null(run.ActiveSlot);
    }

    [Fact]
    public void Terminal_state_is_final_and_ignores_late_events()
    {
        var run = new SimulationRun { Id = Guid.NewGuid(), CreatedAt = Now };
        run.MarkStarted("w1", Now, Now);
        run.Finish(SimulationRunStatus.Stopped, Now, Counters, "user");
        var version = run.Version;

        Assert.False(run.ApplyProgress(new SimulationCounters(999, 0, 0, 0, 0), Now));
        Assert.False(run.MarkStarted("w1", Now, Now));
        Assert.False(run.Finish(SimulationRunStatus.Completed, Now, null, null));
        Assert.False(run.RequestStop(Now));
        Assert.Equal(SimulationRunStatus.Stopped, run.Status);
        Assert.Equal(10, run.Published);
        Assert.Equal(version, run.Version);
    }

    [Fact]
    public void Stop_requested_while_pending_is_not_overwritten_by_a_late_start()
    {
        var run = new SimulationRun { Id = Guid.NewGuid(), CreatedAt = Now };
        Assert.True(run.RequestStop(Now));
        Assert.Equal(SimulationRunStatus.Stopping, run.Status);
        run.MarkStarted("w1", Now, Now);
        Assert.Equal(SimulationRunStatus.Stopping, run.Status);
        Assert.False(run.RequestStop(Now)); // idempotent
        Assert.True(run.Finish(SimulationRunStatus.Stopped, Now, Counters, null));
    }

    [Theory]
    [InlineData(SimulationRunStatus.Completed, SimulationRunStatus.Running)]
    [InlineData(SimulationRunStatus.Interrupted, SimulationRunStatus.Completed)]
    [InlineData(SimulationRunStatus.Stopping, SimulationRunStatus.Running)]
    [InlineData(SimulationRunStatus.Running, SimulationRunStatus.Pending)]
    public void Invalid_transitions(SimulationRunStatus from, SimulationRunStatus to) =>
        Assert.False(RunStateMachine.CanTransition(from, to));

    [Fact]
    public void Idempotency_hash_ignores_device_order_but_not_content()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        var h1 = StartSimulationRun.Hash(new StartSimulationRunRequest { DeviceIds = [a, b], Seed = 1 });
        var h2 = StartSimulationRun.Hash(new StartSimulationRunRequest { DeviceIds = [b, a], Seed = 1 });
        var h3 = StartSimulationRun.Hash(new StartSimulationRunRequest { DeviceIds = [a, b], Seed = 2 });
        Assert.Equal(h1, h2);
        Assert.NotEqual(h1, h3);
    }
}

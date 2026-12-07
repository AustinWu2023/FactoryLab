using System.Collections.Concurrent;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace FactoryLab.UnitTests.Simulation;

public class SimulationRunnerTests
{
    private sealed class FakeConnection(FakeFactory owner, DeviceConnectionInfo info) : IDeviceConnection
    {
        public bool IsConnected { get; private set; }
        public Task ConnectAsync(CancellationToken ct) { IsConnected = true; owner.Connects.Add(info.ClientId); return Task.CompletedTask; }

        public async Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, int qos, bool retain, CancellationToken ct)
        {
            if (owner.PublishGate is { } gate) await gate.WaitAsync(ct);
            owner.Published.Enqueue((topic, owner.Time.GetUtcNow()));
        }

        public Task DisconnectAsync(bool graceful, CancellationToken ct) { IsConnected = false; owner.Disconnects.Add(graceful); return Task.CompletedTask; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeFactory(TimeProvider time) : IDeviceConnectionFactory
    {
        public TimeProvider Time { get; } = time;
        public ConcurrentQueue<(string Topic, DateTimeOffset At)> Published { get; } = new();
        public ConcurrentBag<string> Connects { get; } = [];
        public ConcurrentBag<bool> Disconnects { get; } = [];
        public SemaphoreSlim? PublishGate { get; set; }
        public IDeviceConnection Create(DeviceConnectionInfo info) => new FakeConnection(this, info);
    }

    /// <summary>Advances fake time in tick-sized steps until the condition holds, yielding to background loops.</summary>
    private static async Task DriveAsync(FakeTimeProvider time, Func<bool> until, int maxSteps = 5000)
    {
        for (var i = 0; i < maxSteps && !until(); i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(1);
        }
        Assert.True(until(), "condition not reached while driving fake time");
    }

    [Fact]
    public async Task Run_completes_after_duration_and_reports_counters()
    {
        var time = new FakeTimeProvider(TestData.Start);
        var factory = new FakeFactory(time);
        var runner = new SimulationRunner(TestData.Snapshot(durationSeconds: 5), factory, time, NullLogger.Instance);

        var task = runner.RunAsync(CancellationToken.None);
        await DriveAsync(time, () => task.IsCompleted);
        var result = await task;

        Assert.Equal(SimulationOutcome.Completed, result.Outcome);
        Assert.Equal(5, factory.Published.Count(p => p.Topic.EndsWith("/telemetry")));
        Assert.Equal(factory.Published.Count, result.Counters.Published);
        Assert.Equal(0, result.Counters.Failed);
        Assert.Single(factory.Connects);
        Assert.Contains(true, factory.Disconnects);
    }

    [Fact]
    public async Task Stop_cancels_promptly_and_nothing_is_published_afterwards()
    {
        var time = new FakeTimeProvider(TestData.Start);
        var factory = new FakeFactory(time);
        var runner = new SimulationRunner(TestData.Snapshot(durationSeconds: 3600), factory, time, NullLogger.Instance);
        using var stop = new CancellationTokenSource();

        var task = runner.RunAsync(stop.Token);
        await DriveAsync(time, () => factory.Published.Count(p => p.Topic.EndsWith("/telemetry")) >= 3);
        await stop.CancelAsync();
        await DriveAsync(time, () => task.IsCompleted);
        var result = await task;
        var countAtStop = factory.Published.Count;

        for (var i = 0; i < 50; i++) { time.Advance(TimeSpan.FromSeconds(1)); await Task.Delay(1); }

        Assert.Equal(SimulationOutcome.Stopped, result.Outcome);
        Assert.Equal(countAtStop, factory.Published.Count);
        Assert.True(factory.Published.Count(p => p.Topic.EndsWith("/telemetry")) < 20);
    }

    [Fact]
    public async Task Full_queue_drops_newest_and_counts_instead_of_growing_memory()
    {
        var time = new FakeTimeProvider(TestData.Start);
        var factory = new FakeFactory(time) { PublishGate = new SemaphoreSlim(0) }; // broker "hangs"
        var device = TestData.Device("D1", DeviceType.Sensor, intervalMs: 100);
        var runner = new SimulationRunner(TestData.Snapshot(durationSeconds: 30, devices: [device]), factory, time, NullLogger.Instance,
            new SimulationRunnerOptions { QueueCapacity = 16, PublisherShards = 1, DrainTimeout = TimeSpan.FromSeconds(1), PublishTimeout = TimeSpan.FromSeconds(1) });

        var task = runner.RunAsync(CancellationToken.None);
        await DriveAsync(time, () => runner.Counters.QueueFullDropped > 50);
        factory.PublishGate.Release(10_000);
        await DriveAsync(time, () => task.IsCompleted);
        var result = await task;

        Assert.True(result.Counters.QueueFullDropped > 50);
        Assert.True(result.Counters.Published + result.Counters.Failed + result.Counters.QueueFullDropped >= 300);
    }
}

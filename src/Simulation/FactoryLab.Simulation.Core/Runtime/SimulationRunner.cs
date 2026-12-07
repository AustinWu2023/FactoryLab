using System.Text.Json;
using System.Threading.Channels;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Core.Engine;
using FactoryLab.Simulation.Core.Validation;
using Microsoft.Extensions.Logging;

namespace FactoryLab.Simulation.Core.Runtime;

public sealed record SimulationRunnerOptions
{
    /// <summary>Total bounded queue capacity across publisher shards.</summary>
    public int QueueCapacity { get; init; } = 10_000;
    /// <summary>Publisher loops; each device is pinned to one shard so its messages keep their order.</summary>
    public int PublisherShards { get; init; } = Math.Clamp(Environment.ProcessorCount, 1, 8);
    public int MaxConcurrentConnects { get; init; } = 10;
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan DrainTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan StopDrainTimeout { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan ReconnectBackoff { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan PublishTimeout { get; init; } = TimeSpan.FromSeconds(10);
}

public enum SimulationOutcome { Completed, Stopped, Failed }

public sealed record SimulationRunResult(SimulationOutcome Outcome, SimulationCounters Counters, IReadOnlyList<StepExecution> StepLog, string? Error);

/// <summary>
/// Executes a snapshot in (scaled) real time. Wall clock (via <see cref="TimeProvider"/>) only decides how far the
/// deterministic engine advances; it never influences generated values. Publishing is decoupled through bounded
/// channels: when a shard is full the newest message is dropped and counted (no unbounded memory growth).
/// </summary>
public sealed class SimulationRunner
{
    private readonly SimulationConfigSnapshot _snapshot;
    private readonly IDeviceConnectionFactory _connections;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SimulationRunnerOptions _options;
    private readonly Func<SimulationProgress, CancellationToken, Task> _onProgress;

    private readonly SemaphoreSlim _connectGate;
    private long _published, _failed, _queueFull;
    private SimulationEngine? _engine;

    public SimulationRunner(SimulationConfigSnapshot snapshot, IDeviceConnectionFactory connections, TimeProvider time,
        ILogger logger, SimulationRunnerOptions? options = null, Func<SimulationProgress, CancellationToken, Task>? onProgress = null)
    {
        _snapshot = snapshot;
        _connections = connections;
        _time = time;
        _logger = logger;
        _options = options ?? new SimulationRunnerOptions();
        _onProgress = onProgress ?? ((_, _) => Task.CompletedTask);
        _connectGate = new SemaphoreSlim(_options.MaxConcurrentConnects);
    }

    public SimulationCounters Counters => new(
        Interlocked.Read(ref _published), Interlocked.Read(ref _failed),
        _engine?.InjectedDrops ?? 0, Interlocked.Read(ref _queueFull), _engine?.InjectedDuplicates ?? 0);

    /// <param name="stopToken">Cancel to stop the run (user stop or shutdown).</param>
    public async Task<SimulationRunResult> RunAsync(CancellationToken stopToken)
    {
        var startTime = _time.GetUtcNow();
        var startTimestamp = _time.GetTimestamp();
        var engine = _engine = new SimulationEngine(_snapshot, startTime);
        var devices = CreateDevices();

        var shardCount = Math.Max(1, Math.Min(_options.PublisherShards, devices.Length));
        var perShard = Math.Max(16, _options.QueueCapacity / shardCount);
        var shards = Enumerable.Range(0, shardCount).Select(_ => Channel.CreateBounded<SimulationOutput>(
            new BoundedChannelOptions(perShard) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait })).ToArray();

        using var publishCts = new CancellationTokenSource();
        var consumers = shards.Select(s => Task.Run(() => ConsumeAsync(s.Reader, devices, publishCts.Token))).ToArray();

        var outcome = SimulationOutcome.Completed;
        string? error = null;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(SimulationEngine.TickMs), _time);
            var nextProgress = _options.ProgressInterval;
            do
            {
                var elapsed = _time.GetElapsedTime(startTimestamp);
                Enqueue(shards, engine.AdvanceTo((long)elapsed.TotalMilliseconds));
                if (engine.ReachedEnd) break;
                if (elapsed >= nextProgress)
                {
                    nextProgress = elapsed + _options.ProgressInterval;
                    await SafeProgressAsync(elapsed, stopToken).ConfigureAwait(false);
                }
            }
            while (await timer.WaitForNextTickAsync(stopToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stopToken.IsCancellationRequested)
        {
            outcome = SimulationOutcome.Stopped;
        }
        catch (Exception ex)
        {
            outcome = SimulationOutcome.Failed;
            error = ex.Message;
            _logger.LogError(ex, "Simulation run {RunId} failed", _snapshot.RunId);
        }

        // Final retained status + disconnects. Wait (bounded) so they are not lost when shards are full.
        foreach (var output in engine.Finish())
            await shards[output.DeviceIndex % shards.Length].Writer.WriteAsync(output, CancellationToken.None).ConfigureAwait(false);
        foreach (var s in shards) s.Writer.TryComplete();

        var drain = outcome == SimulationOutcome.Stopped ? _options.StopDrainTimeout : _options.DrainTimeout;
        var all = Task.WhenAll(consumers);
        if (await Task.WhenAny(all, Task.Delay(drain, _time)).ConfigureAwait(false) != all)
        {
            _logger.LogWarning("Run {RunId}: publish queues not drained within {Timeout}; cancelling in-flight work", _snapshot.RunId, drain);
            await publishCts.CancelAsync().ConfigureAwait(false);
            try { await all.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }

        foreach (var d in devices)
        {
            try { if (d.IsConnected) await d.DisconnectAsync(true, CancellationToken.None).ConfigureAwait(false); } catch { /* best effort */ }
            await d.DisposeAsync().ConfigureAwait(false);
        }

        return new SimulationRunResult(outcome, Counters, engine.StepLog, error);
    }

    private void Enqueue(Channel<SimulationOutput>[] shards, IReadOnlyList<SimulationOutput> outputs)
    {
        foreach (var output in outputs)
        {
            if (!shards[output.DeviceIndex % shards.Length].Writer.TryWrite(output))
            {
                // Explicit strategy: drop the newest output and count it. Connect/disconnect commands are also
                // subject to this bound; the consumer reconnects lazily when it next sees a publish.
                Interlocked.Increment(ref _queueFull);
            }
        }
    }

    private IDeviceConnection[] CreateDevices()
    {
        var devices = _snapshot.Devices.Select(d =>
        {
            var willTopic = $"{TopicTemplate.BuildBase(d.TopicTemplate, d.FactoryCode, d.LineCode, d.DeviceCode)}/{TopicTemplate.Suffix(MessageKind.Status)}";
            var will = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schemaVersion = 1,
                messageId = $"{_snapshot.RunId:N}:{d.DeviceCode}:will",
                runId = _snapshot.RunId.ToString("N"),
                deviceId = d.DeviceCode,
                connection = nameof(ConnectionState.Disconnected),
                reason = "LastWill",
            }, FactoryLabJson.Options);
            var clientId = $"factorylab-{_snapshot.RunId:N}-{d.FactoryCode}-{d.DeviceCode}";
            return _connections.Create(new DeviceConnectionInfo(_snapshot.RunId, d.DeviceCode, clientId, willTopic, will, d.Qos));
        }).ToArray();
        // Connections are opened by the publisher loops on the first Connect output (t=0), with bounded concurrency.
        return devices;
    }

    private async Task ConsumeAsync(ChannelReader<SimulationOutput> reader, IDeviceConnection[] devices, CancellationToken ct)
    {
        var nextReconnect = new Dictionary<int, long>();
        var simulatedOffline = new HashSet<int>();
        try
        {
            await foreach (var output in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                var device = devices[output.DeviceIndex];
                switch (output.Type)
                {
                    case SimulationOutputType.Connect:
                        simulatedOffline.Remove(output.DeviceIndex);
                        await TryConnectAsync(output.DeviceIndex, device, nextReconnect, force: true, ct).ConfigureAwait(false);
                        break;
                    case SimulationOutputType.Disconnect:
                        if (!output.Graceful) simulatedOffline.Add(output.DeviceIndex);
                        try { await device.DisconnectAsync(output.Graceful, ct).ConfigureAwait(false); }
                        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogDebug(ex, "Disconnect failed"); }
                        break;
                    case SimulationOutputType.Publish:
                        if (!device.IsConnected && (simulatedOffline.Contains(output.DeviceIndex)
                            || !await TryConnectAsync(output.DeviceIndex, device, nextReconnect, force: false, ct).ConfigureAwait(false)))
                        {
                            Interlocked.Increment(ref _failed);
                            break;
                        }
                        await PublishAsync(device, output, ct).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private async Task PublishAsync(IDeviceConnection device, SimulationOutput output, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(output.Payload, FactoryLabJson.Options);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.PublishTimeout);
        try
        {
            await device.PublishAsync(output.Topic!, bytes, output.Qos, output.Retain, timeout.Token).ConfigureAwait(false);
            Interlocked.Increment(ref _published);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // Log the first failures loudly, then only at debug level to avoid flooding during broker outages.
            if (Interlocked.Increment(ref _failed) <= 5) _logger.LogWarning(ex, "Publish to {Topic} failed", output.Topic);
            else _logger.LogDebug(ex, "Publish to {Topic} failed", output.Topic);
        }
    }

    private async Task<bool> TryConnectAsync(int index, IDeviceConnection device, Dictionary<int, long> nextReconnect, bool force, CancellationToken ct)
    {
        if (device.IsConnected) return true;
        var now = _time.GetTimestamp();
        if (!force && nextReconnect.TryGetValue(index, out var allowedAt) && now < allowedAt) return false;
        await _connectGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await device.ConnectAsync(ct).ConfigureAwait(false);
            nextReconnect.Remove(index);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            nextReconnect[index] = now + (long)(_options.ReconnectBackoff.TotalSeconds * _time.TimestampFrequency);
            _logger.LogWarning("Device {Index} connect failed: {Message}", index, ex.Message);
            return false;
        }
        finally { _connectGate.Release(); }
    }

    private async Task SafeProgressAsync(TimeSpan elapsed, CancellationToken ct)
    {
        try { await _onProgress(new SimulationProgress(_snapshot.RunId, elapsed.TotalSeconds, Counters), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Progress callback failed"); }
    }
}

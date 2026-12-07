using System.Collections.Concurrent;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Modules.Simulation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FactoryLab.Modules.Simulation.Messaging;

public sealed record WorkerStatus(string WorkerId, Guid? ActiveRunId, DateTimeOffset LastSeenAt);

/// <summary>In-memory view of Worker heartbeats (MVP: a single Worker instance).</summary>
public sealed class WorkerStatusTracker
{
    private readonly ConcurrentDictionary<string, WorkerStatus> _workers = new();

    internal void Seen(WorkerHeartbeat hb, DateTimeOffset now) =>
        _workers[hb.WorkerId] = new WorkerStatus(hb.WorkerId, hb.ActiveRunId, now);

    public IReadOnlyList<WorkerStatus> Snapshot() => _workers.Values.OrderBy(w => w.WorkerId).ToList();
}

/// <summary>
/// Marks runs Interrupted when the Worker stops sending heartbeats (Running/Stopping), or never picks up a
/// Pending run before its start command expires. MVP Workers do not resume runs after a restart.
/// </summary>
internal sealed class RunSupervisor(IServiceScopeFactory scopes, TimeProvider time, IOptions<SimulationOptions> options,
    ILogger<RunSupervisor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.SupervisorIntervalSeconds), time);
        do
        {
            try { await CheckAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Run supervision cycle failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    internal async Task<int> CheckAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SimulationDbContext>();
        var now = time.GetUtcNow();
        var heartbeatDeadline = now.AddSeconds(-options.Value.HeartbeatTimeoutSeconds);
        var pendingDeadline = now.AddSeconds(-options.Value.PendingTimeoutSeconds);

        var active = await db.Runs.Where(r => r.ActiveSlot != null).ToListAsync(ct);
        var changed = new List<RunStatusNotification>();
        foreach (var run in active)
        {
            string? reason = null;
            if (run.LastHeartbeatAt is null)
            {
                // Never picked up by a Worker (the StartSimulation command expires at the same deadline).
                if (run.CreatedAt < pendingDeadline)
                    reason = $"Worker did not start the run within {options.Value.PendingTimeoutSeconds}s.";
            }
            else if (run.LastHeartbeatAt < heartbeatDeadline)
            {
                reason = $"No Worker heartbeat for {options.Value.HeartbeatTimeoutSeconds}s.";
            }
            if (reason is null) continue;
            if (run.Finish(SimulationRunStatus.Interrupted, now, null, reason))
            {
                logger.LogWarning("Run {RunId} interrupted: {Reason}", run.Id, reason);
                changed.Add(new(run.Id, run.Status.ToString(), run.StartedAt, run.EndedAt, run.Error, run.Counters));
            }
        }
        if (changed.Count == 0) return 0;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return 0; } // a concurrent event won; re-evaluated next cycle

        var notifier = scope.ServiceProvider.GetRequiredService<IRunStatusNotifier>();
        foreach (var n in changed) await notifier.RunStatusChangedAsync(n, ct);
        return changed.Count;
    }
}

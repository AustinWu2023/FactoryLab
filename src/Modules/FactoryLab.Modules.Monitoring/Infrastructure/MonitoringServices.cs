using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Contracts.Modules;
using FactoryLab.Infrastructure.Messaging.Amqp;
using FactoryLab.Modules.Monitoring.Domain;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client.Events;

namespace FactoryLab.Modules.Monitoring.Infrastructure;

/// <summary>SignalR hub: clients join the dashboard group or a run group; updates are pushed (throttled) by the flusher.</summary>
internal sealed class MonitoringHubEndpoint : Hub
{
    public Task SubscribeDashboard() => Groups.AddToGroupAsync(Context.ConnectionId, MonitoringHub.DashboardGroup);
    public Task SubscribeRun(Guid runId) => Groups.AddToGroupAsync(Context.ConnectionId, MonitoringHub.RunGroup(runId));
    public Task UnsubscribeRun(Guid runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, MonitoringHub.RunGroup(runId));
}

/// <summary>Consumes MQTT traffic mirrored by RabbitMQ (amq.topic) through a bounded AMQP queue.</summary>
internal sealed class MonitoringConsumer(RabbitMqConnection connection, MonitoringStore store, TimeProvider time, ILogger<MonitoringConsumer> logger)
    : AmqpConsumerService(connection, logger)
{
    protected override string QueueName => AmqpTopology.ApiMonitoringQueue;
    protected override ushort Prefetch => 200;

    protected override Task<ConsumeResult> HandleAsync(BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        // Monitoring is best effort: malformed or stale messages are acked and counted, never requeued.
        store.Apply(delivery.RoutingKey, delivery.Body.Span, time.GetUtcNow());
        return Task.FromResult(ConsumeResult.Ack);
    }
}

/// <summary>Every second: persists changed snapshots and pushes them once to SignalR (not per telemetry message).</summary>
internal sealed class MonitoringFlusher(MonitoringStore store, IServiceScopeFactory scopes, IHubContext<MonitoringHubEndpoint> hub,
    TimeProvider time, ILogger<MonitoringFlusher> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await LoadAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try { await FlushAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Monitoring flush failed"); }
        }
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 30 && !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
                store.Load(await db.DeviceSnapshots.AsNoTracking().ToListAsync(ct));
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Loading snapshots failed (database not ready?)");
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
    }

    internal async Task FlushAsync(CancellationToken ct)
    {
        var dirty = store.TakeDirty();
        if (dirty.Count == 0) return;

        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MonitoringDbContext>();
            var keys = dirty.Select(d => d.DeviceKey).ToList();
            var existing = await db.DeviceSnapshots.Where(s => keys.Contains(s.DeviceKey)).ToDictionaryAsync(s => s.DeviceKey, ct);
            foreach (var d in dirty)
            {
                if (existing.TryGetValue(d.DeviceKey, out var row)) db.Entry(row).CurrentValues.SetValues(d);
                else db.DeviceSnapshots.Add(d);
            }
            await db.SaveChangesAsync(ct);
        }

        var dtos = dirty.Select(MonitoringStore.ToDto).ToList();
        await hub.Clients.Group(MonitoringHub.DashboardGroup).SendAsync(MonitoringHub.SnapshotsUpdated, dtos, ct);
        foreach (var group in dtos.Where(d => d.RunId is not null).GroupBy(d => d.RunId!))
            if (Guid.TryParseExact(group.Key, "N", out var runId))
                await hub.Clients.Group(MonitoringHub.RunGroup(runId)).SendAsync(MonitoringHub.SnapshotsUpdated, group.ToList(), ct);
    }
}

internal sealed class SignalRRunStatusNotifier(IHubContext<MonitoringHubEndpoint> hub) : IRunStatusNotifier
{
    public async Task RunStatusChangedAsync(RunStatusNotification notification, CancellationToken ct)
    {
        await hub.Clients.Group(MonitoringHub.RunGroup(notification.RunId)).SendAsync(MonitoringHub.RunStatusChanged, notification, ct);
        await hub.Clients.Group(MonitoringHub.DashboardGroup).SendAsync(MonitoringHub.RunStatusChanged, notification, ct);
    }
}

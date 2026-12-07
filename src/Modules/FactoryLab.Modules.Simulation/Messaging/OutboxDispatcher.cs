using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Contracts.Modules;
using FactoryLab.Infrastructure.Messaging.Amqp;
using FactoryLab.Modules.Simulation.Domain;
using FactoryLab.Modules.Simulation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace FactoryLab.Modules.Simulation.Messaging;

/// <summary>
/// Publishes pending outbox rows with publisher confirms (mandatory). A row is marked dispatched only after the broker
/// confirmed it; failures are retried with bounded exponential backoff. Re-sending is allowed (consumers are idempotent).
/// </summary>
internal sealed class OutboxDispatcher(
    IServiceScopeFactory scopes, IAmqpPublisher publisher, OutboxSignal signal, TimeProvider time,
    IOptions<SimulationOptions> options, ILogger<OutboxDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await DispatchBatchAsync(stoppingToken);
                if (processed > 0) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Outbox dispatch cycle failed"); }

            try { await signal.WaitAsync(TimeSpan.FromSeconds(1), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    internal async Task<int> DispatchBatchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SimulationDbContext>();
        var now = time.GetUtcNow();
        var batchSize = options.Value.OutboxBatchSize;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.OutboxMessages
            .FromSqlInterpolated($"""
                SELECT * FROM simulation.outbox_messages
                WHERE dispatched_at IS NULL AND failed_at IS NULL AND next_attempt_at <= {now}
                ORDER BY created_at
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);
        if (batch.Count == 0) return 0;

        var failedStarts = new List<Guid>();
        foreach (var message in batch)
        {
            message.Attempts++;
            try
            {
                var envelope = JsonSerializer.Deserialize<MessageEnvelope>(message.Payload, FactoryLabJson.Options)!;
                await publisher.PublishAsync(message.Exchange, message.RoutingKey, envelope, ct);
                message.DispatchedAt = time.GetUtcNow();
                message.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                message.LastError = Truncate(ex.Message, 2000);
                if (message.Attempts >= options.Value.OutboxMaxAttempts)
                {
                    message.FailedAt = time.GetUtcNow();
                    logger.LogError("Outbox message {MessageId} ({Type}) failed permanently after {Attempts} attempts: {Error}",
                        message.MessageId, message.Type, message.Attempts, ex.Message);
                    if (message.Type == MessageTypes.StartSimulation) failedStarts.Add(message.RunId);
                }
                else
                {
                    var backoff = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, message.Attempts)));
                    message.NextAttemptAt = time.GetUtcNow() + backoff;
                }
            }
        }

        var notifications = new List<RunStatusNotification>();
        if (failedStarts.Count > 0)
        {
            var runs = await db.Runs.Where(r => failedStarts.Contains(r.Id)).ToListAsync(ct);
            foreach (var run in runs)
                if (run.Finish(SimulationRunStatus.Failed, time.GetUtcNow(), null, "StartSimulation command could not be delivered to RabbitMQ."))
                    notifications.Add(new(run.Id, run.Status.ToString(), run.StartedAt, run.EndedAt, run.Error, run.Counters));
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (notifications.Count > 0)
        {
            var notifier = scope.ServiceProvider.GetRequiredService<IRunStatusNotifier>();
            foreach (var n in notifications) await notifier.RunStatusChangedAsync(n, ct);
        }
        return batch.Count(m => m.DispatchedAt is not null);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Infrastructure.Messaging.Amqp;
using FactoryLab.Modules.Simulation.Domain;
using FactoryLab.Modules.Simulation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client.Events;

namespace FactoryLab.Modules.Simulation.Messaging;

/// <summary>
/// Consumes Worker lifecycle events. Each event is applied in one DB transaction together with an inbox row
/// (unique per messageId+consumer), then ACKed manually, so redeliveries are de-duplicated.
/// </summary>
internal sealed class SimulationEventConsumer(
    RabbitMqConnection connection, IServiceScopeFactory scopes, WorkerStatusTracker workers, TimeProvider time,
    ILogger<SimulationEventConsumer> logger) : AmqpConsumerService(connection, logger)
{
    internal const string ConsumerName = "api.simulation-events";

    protected override string QueueName => AmqpTopology.ApiEventsQueue;

    protected override async Task<ConsumeResult> HandleAsync(BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        MessageEnvelope? envelope;
        try { envelope = JsonSerializer.Deserialize<MessageEnvelope>(delivery.Body.Span, FactoryLabJson.Options); }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Malformed event; dead-lettering");
            return ConsumeResult.Reject;
        }
        if (envelope is null || envelope.SchemaVersion != MessageEnvelope.CurrentSchemaVersion)
        {
            logger.LogError("Unsupported event envelope (schemaVersion {Version}); dead-lettering", envelope?.SchemaVersion);
            return ConsumeResult.Reject;
        }
        using var scope = scopes.CreateScope();
        var processor = new SimulationEventProcessor(scope.ServiceProvider.GetRequiredService<SimulationDbContext>(),
            scope.ServiceProvider.GetRequiredService<IRunStatusNotifier>(), workers, time, logger);
        return await processor.ProcessAsync(envelope, ct);
    }
}

/// <summary>Applies one event envelope. Separated from the AMQP consumer so it can be tested directly.</summary>
internal sealed class SimulationEventProcessor(
    SimulationDbContext db, IRunStatusNotifier notifier, WorkerStatusTracker workers, TimeProvider time, ILogger logger)
{
    public async Task<ConsumeResult> ProcessAsync(MessageEnvelope envelope, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (envelope.Type == MessageTypes.WorkerHeartbeat)
        {
            var hb = envelope.GetPayload<WorkerHeartbeat>();
            workers.Seen(hb, now);
            if (hb.ActiveRunId is { } activeId && await db.Runs.FirstOrDefaultAsync(r => r.Id == activeId, ct) is { } active)
            {
                active.Heartbeat(now);
                try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { /* a newer update won; heartbeat is idempotent */ }
            }
            return ConsumeResult.Ack;
        }

        RunStatusNotification? notification = null;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (await db.InboxMessages.AnyAsync(m => m.MessageId == envelope.MessageId && m.Consumer == SimulationEventConsumer.ConsumerName, ct))
            {
                logger.LogDebug("Duplicate event {MessageId} ignored", envelope.MessageId);
                return ConsumeResult.Ack;
            }
            db.InboxMessages.Add(new InboxMessage
            {
                MessageId = envelope.MessageId, Consumer = SimulationEventConsumer.ConsumerName, Type = envelope.Type, ProcessedAt = now,
            });

            var run = await db.Runs.FirstOrDefaultAsync(r => r.Id == envelope.RunId, ct);
            if (run is null)
                logger.LogWarning("Event {Type} for unknown run {RunId} ignored", envelope.Type, envelope.RunId);
            else if (Apply(run, envelope, now))
                notification = new RunStatusNotification(run.Id, run.Status.ToString(), run.StartedAt, run.EndedAt, run.Error, run.Counters);

            try
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ConsumeResult.Retry;
            }
            catch (DbUpdateException ex) when (PostgresErrors.IsUniqueViolation(ex))
            {
                return ConsumeResult.Ack; // processed concurrently by another delivery
            }
        }
        if (notification is not null) await notifier.RunStatusChangedAsync(notification, ct);
        return ConsumeResult.Ack;
    }

    private bool Apply(SimulationRun run, MessageEnvelope envelope, DateTimeOffset now)
    {
        switch (envelope.Type)
        {
            case MessageTypes.SimulationStarted:
            {
                var e = envelope.GetPayload<SimulationStarted>();
                if (RunStateMachine.IsTerminal(run.Status))
                {
                    // The run already ended (e.g. Interrupted). Ask the Worker to stop the orphaned execution.
                    OutboxWriter.Add(db, AmqpTopology.CommandsExchange, AmqpTopology.StopRoutingKey,
                        MessageEnvelope.Create(MessageTypes.StopSimulation, run.Id, new StopSimulationCommand(run.Id, $"Run already {run.Status}"), now), now);
                    return false;
                }
                run.MarkStarted(e.WorkerId, e.StartedAt, now);
                return true;
            }
            case MessageTypes.SimulationProgress:
                return run.ApplyProgress(envelope.GetPayload<SimulationProgress>().Counters, now);
            case MessageTypes.SimulationCompleted:
            {
                var e = envelope.GetPayload<SimulationCompleted>();
                return run.Finish(SimulationRunStatus.Completed, e.EndedAt, e.Counters, null);
            }
            case MessageTypes.SimulationStopped:
            {
                var e = envelope.GetPayload<SimulationStopped>();
                return run.Finish(SimulationRunStatus.Stopped, e.EndedAt, e.Counters, e.Reason);
            }
            case MessageTypes.SimulationFailed:
            {
                var e = envelope.GetPayload<SimulationFailed>();
                return run.Finish(SimulationRunStatus.Failed, e.EndedAt, e.Counters, e.Error);
            }
            default:
                logger.LogWarning("Unknown event type {Type}", envelope.Type);
                return false;
        }
    }
}

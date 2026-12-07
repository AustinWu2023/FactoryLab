using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Infrastructure.Messaging.Amqp;
using RabbitMQ.Client.Events;

namespace FactoryLab.Simulation.Worker;

/// <summary>Consumes Start/Stop commands (manual ACK). Failures are retried a bounded number of times, then dead-lettered.</summary>
public sealed class CommandConsumer(RabbitMqConnection connection, SimulationRunManager runs, ILogger<CommandConsumer> logger)
    : AmqpConsumerService(connection, logger)
{
    protected override string QueueName => AmqpTopology.WorkerCommandsQueue;
    protected override ushort Prefetch => 10;

    protected override async Task<ConsumeResult> HandleAsync(BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        MessageEnvelope? envelope;
        try { envelope = JsonSerializer.Deserialize<MessageEnvelope>(delivery.Body.Span, FactoryLabJson.Options); }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Malformed command; dead-lettering");
            return ConsumeResult.Reject;
        }
        if (envelope is null || envelope.SchemaVersion != MessageEnvelope.CurrentSchemaVersion) return ConsumeResult.Reject;

        switch (envelope.Type)
        {
            case MessageTypes.StartSimulation:
                await runs.HandleStartAsync(envelope.GetPayload<StartSimulationCommand>(), ct);
                return ConsumeResult.Ack;
            case MessageTypes.StopSimulation:
                await runs.HandleStopAsync(envelope.GetPayload<StopSimulationCommand>(), ct);
                return ConsumeResult.Ack;
            default:
                logger.LogError("Unknown command type {Type}; dead-lettering", envelope.Type);
                return ConsumeResult.Reject;
        }
    }
}

/// <summary>Publishes a WorkerHeartbeat periodically; the API uses it to detect a dead Worker.</summary>
public sealed class HeartbeatService(IAmqpPublisher publisher, SimulationRunManager runs, TimeProvider time,
    Microsoft.Extensions.Options.IOptions<WorkerOptions> options, ILogger<HeartbeatService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.HeartbeatIntervalSeconds), time);
        do
        {
            try
            {
                var now = time.GetUtcNow();
                var hb = new WorkerHeartbeat(options.Value.WorkerId, runs.ActiveRunId, now);
                await publisher.PublishAsync(AmqpTopology.EventsExchange, AmqpTopology.EventRoutingKey(MessageTypes.WorkerHeartbeat),
                    MessageEnvelope.Create(MessageTypes.WorkerHeartbeat, hb.ActiveRunId ?? Guid.Empty, hb, now), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Heartbeat publish failed: {Message}", ex.Message); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

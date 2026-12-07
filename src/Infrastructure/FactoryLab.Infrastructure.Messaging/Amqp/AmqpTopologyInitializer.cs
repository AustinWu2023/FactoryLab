using FactoryLab.Contracts.Messaging;
using RabbitMQ.Client;

namespace FactoryLab.Infrastructure.Messaging.Amqp;

/// <summary>
/// Declares exchanges, queues and bindings idempotently. Both API and Worker call it on startup.
/// Command/event queues are quorum queues with a bounded delivery limit and a dead-letter queue (no infinite requeue).
/// The monitoring queue is bounded (x-max-length, drop-head) so a slow consumer cannot grow broker memory unbounded.
/// </summary>
public static class AmqpTopologyInitializer
{
    public static async Task DeclareAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(AmqpTopology.CommandsExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(AmqpTopology.EventsExchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(AmqpTopology.DeadLetterExchange, ExchangeType.Direct, durable: true, autoDelete: false, cancellationToken: ct);

        await DeclareQuorumWithDlqAsync(channel, AmqpTopology.WorkerCommandsQueue, AmqpTopology.WorkerCommandsDlq, ct);
        await channel.QueueBindAsync(AmqpTopology.WorkerCommandsQueue, AmqpTopology.CommandsExchange, AmqpTopology.StartRoutingKey, cancellationToken: ct);
        await channel.QueueBindAsync(AmqpTopology.WorkerCommandsQueue, AmqpTopology.CommandsExchange, AmqpTopology.StopRoutingKey, cancellationToken: ct);

        await DeclareQuorumWithDlqAsync(channel, AmqpTopology.ApiEventsQueue, AmqpTopology.ApiEventsDlq, ct);
        await channel.QueueBindAsync(AmqpTopology.ApiEventsQueue, AmqpTopology.EventsExchange, "simulation.*", cancellationToken: ct);
        await channel.QueueBindAsync(AmqpTopology.ApiEventsQueue, AmqpTopology.EventsExchange, "worker.heartbeat", cancellationToken: ct);

        await channel.QueueDeclareAsync(AmqpTopology.ApiMonitoringQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "classic",
                ["x-max-length"] = AmqpTopology.MonitoringQueueMaxLength,
                ["x-overflow"] = "drop-head",
            }, cancellationToken: ct);
        foreach (var key in AmqpTopology.MonitoringBindings)
            await channel.QueueBindAsync(AmqpTopology.ApiMonitoringQueue, AmqpTopology.MqttExchange, key, cancellationToken: ct);
    }

    private static async Task DeclareQuorumWithDlqAsync(IChannel channel, string queue, string dlq, CancellationToken ct)
    {
        await channel.QueueDeclareAsync(dlq, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: ct);
        await channel.QueueBindAsync(dlq, AmqpTopology.DeadLetterExchange, queue, cancellationToken: ct);
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = AmqpTopology.DeliveryLimit,
                ["x-dead-letter-exchange"] = AmqpTopology.DeadLetterExchange,
                ["x-dead-letter-routing-key"] = queue,
            }, cancellationToken: ct);
    }
}

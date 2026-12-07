using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FactoryLab.Infrastructure.Messaging.Amqp;

public enum ConsumeResult
{
    Ack,
    /// <summary>Transient failure: nack + requeue. The quorum queue delivery limit bounds the retries, then dead-letters.</summary>
    Retry,
    /// <summary>Poison message: reject without requeue → dead-letter queue (if configured).</summary>
    Reject,
}

/// <summary>Long-running AMQP consumer with manual ACK, bounded prefetch and automatic reconnect.</summary>
public abstract class AmqpConsumerService(RabbitMqConnection connection, ILogger logger) : BackgroundService
{
    protected abstract string QueueName { get; }
    protected virtual ushort Prefetch => 20;

    protected abstract Task<ConsumeResult> HandleAsync(BasicDeliverEventArgs delivery, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var channel = await connection.CreateChannelAsync(publisherConfirms: false, stoppingToken);
                await AmqpTopologyInitializer.DeclareAsync(channel, stoppingToken);
                await channel.BasicQosAsync(0, Prefetch, false, stoppingToken);

                var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) => { closed.TrySetResult(); return Task.CompletedTask; };

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    ConsumeResult result;
                    try { result = await HandleAsync(delivery, stoppingToken); }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogError(ex, "Handling message {DeliveryTag} from {Queue} failed; will retry (bounded)", delivery.DeliveryTag, QueueName);
                        result = ConsumeResult.Retry;
                    }
                    catch (OperationCanceledException) { return; }

                    switch (result)
                    {
                        case ConsumeResult.Ack: await channel.BasicAckAsync(delivery.DeliveryTag, false); break;
                        case ConsumeResult.Retry: await channel.BasicNackAsync(delivery.DeliveryTag, false, requeue: true); break;
                        case ConsumeResult.Reject: await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false); break;
                    }
                };
                await channel.BasicConsumeAsync(QueueName, autoAck: false, consumer, stoppingToken);
                logger.LogInformation("Consuming {Queue}", QueueName);

                await Task.WhenAny(closed.Task, Task.Delay(Timeout.Infinite, stoppingToken));
                if (!stoppingToken.IsCancellationRequested) logger.LogWarning("Channel for {Queue} closed; reconnecting", QueueName);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning("Consumer for {Queue} unavailable: {Message}. Retrying in 5s", QueueName, ex.Message);
            }
            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}

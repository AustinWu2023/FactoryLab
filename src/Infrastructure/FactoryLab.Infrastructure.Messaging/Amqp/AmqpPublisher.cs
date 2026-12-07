using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Messaging;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace FactoryLab.Infrastructure.Messaging.Amqp;

public interface IAmqpPublisher
{
    /// <summary>
    /// Publishes with publisher confirms and mandatory=true. Completes only after the broker confirmed the
    /// message; throws when it was nacked or returned as unroutable.
    /// </summary>
    Task PublishAsync(string exchange, string routingKey, MessageEnvelope envelope, CancellationToken ct);
}

public sealed class AmqpPublisher(RabbitMqConnection connection, ILogger<AmqpPublisher> logger) : IAmqpPublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChannel? _channel;
    private bool _topologyDeclared;

    public async Task PublishAsync(string exchange, string routingKey, MessageEnvelope envelope, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(envelope, FactoryLabJson.Options);
        var props = new BasicProperties
        {
            MessageId = envelope.MessageId,
            CorrelationId = envelope.CorrelationId,
            Type = envelope.Type,
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(envelope.Timestamp.ToUnixTimeSeconds()),
        };

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var channel = await GetChannelAsync(ct).ConfigureAwait(false);
            try
            {
                // With confirmation tracking enabled this awaits the broker ack and throws PublishException on nack/return.
                await channel.BasicPublishAsync(exchange, routingKey, mandatory: true, props, body, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Publish {Type} ({MessageId}) to {Exchange}/{RoutingKey} failed: {Message}",
                    envelope.Type, envelope.MessageId, exchange, routingKey, ex.Message);
                await ResetChannelAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true }) return _channel;
        await ResetChannelAsync().ConfigureAwait(false);
        _channel = await connection.CreateChannelAsync(publisherConfirms: true, ct).ConfigureAwait(false);
        if (!_topologyDeclared)
        {
            await AmqpTopologyInitializer.DeclareAsync(_channel, ct).ConfigureAwait(false);
            _topologyDeclared = true;
        }
        return _channel;
    }

    private async Task ResetChannelAsync()
    {
        if (_channel is null) return;
        try { await _channel.DisposeAsync().ConfigureAwait(false); } catch { }
        _channel = null;
    }

    public async ValueTask DisposeAsync()
    {
        await ResetChannelAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}

using System.Text;
using System.Text.Json;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Infrastructure.Messaging;
using FactoryLab.Infrastructure.Messaging.Amqp;
using FactoryLab.Infrastructure.Messaging.Mqtt;
using FactoryLab.Simulation.Core.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace FactoryLab.IntegrationTests;

[Collection(InfrastructureCollection.Name)]
public sealed class BrokerTests(InfrastructureFixture infra)
{
    private MqttDeviceConnectionFactory MqttFactory() => new(Options.Create(new MqttOptions
    {
        Host = infra.RabbitHost, Port = infra.MqttPublicPort, UserName = InfrastructureFixture.User, Password = InfrastructureFixture.Password,
    }), NullLoggerFactory.Instance);

    private RabbitMqConnection Amqp() => new(Options.Create(new RabbitMqOptions
    {
        HostName = infra.RabbitHost, Port = infra.AmqpPort, UserName = InfrastructureFixture.User, Password = InfrastructureFixture.Password, ClientName = "it-broker",
    }), NullLogger<RabbitMqConnection>.Instance);

    private static DeviceConnectionInfo Info(string device) => new(Guid.NewGuid(), device, $"it-{device}-{Guid.NewGuid():N}",
        $"factory/F1/L1/{device}/status", Encoding.UTF8.GetBytes($$"""{"deviceId":"{{device}}","connection":"Disconnected","reason":"LastWill"}"""), 1);

    [Fact]
    public async Task Mqtt_publish_reaches_external_subscriber_with_exact_topic_and_payload()
    {
        await using var subscriber = await TestSubscriber.ConnectAsync(infra, "factory/F1/L1/BRK-1/#");
        await using var device = MqttFactory().Create(Info("BRK-1"));
        await device.ConnectAsync(CancellationToken.None);

        var payload = """{"schemaVersion":1,"sequence":1,"data":{"temperature":42.6}}""";
        await device.PublishAsync("factory/F1/L1/BRK-1/telemetry", Encoding.UTF8.GetBytes(payload), 1, false, CancellationToken.None);

        await Wait.UntilAsync(() => subscriber.Messages.Any(m => m.Topic.EndsWith("/telemetry")), TimeSpan.FromSeconds(10), "telemetry received");
        var received = subscriber.Messages.First(m => m.Topic.EndsWith("/telemetry"));
        Assert.Equal("factory/F1/L1/BRK-1/telemetry", received.Topic);
        Assert.Equal(payload, received.Payload);
    }

    [Fact]
    public async Task Mqtt_topic_is_mapped_to_amqp_routing_key_on_the_monitoring_queue()
    {
        await using var amqp = Amqp();
        await using var channel = await amqp.CreateChannelAsync(false, CancellationToken.None);
        await AmqpTopologyInitializer.DeclareAsync(channel, CancellationToken.None);
        await channel.QueuePurgeAsync(AmqpTopology.ApiMonitoringQueue);

        await using var device = MqttFactory().Create(Info("BRK-2"));
        await device.ConnectAsync(CancellationToken.None);
        await device.PublishAsync("factory/F1/L1/BRK-2/telemetry", Encoding.UTF8.GetBytes("{}"), 1, false, CancellationToken.None);
        await device.PublishAsync("factory/F1/L1/BRK-2/heartbeat", Encoding.UTF8.GetBytes("{}"), 1, false, CancellationToken.None);

        BasicGetResult? got = null;
        await Wait.UntilAsync(async () => (got = await channel.BasicGetAsync(AmqpTopology.ApiMonitoringQueue, autoAck: true)) is not null,
            TimeSpan.FromSeconds(10), "message routed to monitoring queue");
        Assert.Equal("factory.F1.L1.BRK-2.telemetry", got!.RoutingKey);
        Assert.Equal(AmqpTopology.MqttExchange, got.Exchange);
        await Task.Delay(500);
        Assert.Null(await channel.BasicGetAsync(AmqpTopology.ApiMonitoringQueue, autoAck: true)); // heartbeat is not bound
    }

    [Fact]
    public async Task Abrupt_disconnect_publishes_the_retained_last_will()
    {
        await using var subscriber = await TestSubscriber.ConnectAsync(infra, "factory/F1/L1/BRK-3/status");
        await using var device = MqttFactory().Create(Info("BRK-3"));
        await device.ConnectAsync(CancellationToken.None);
        await device.DisconnectAsync(graceful: false, CancellationToken.None);

        await Wait.UntilAsync(() => subscriber.Messages.Any(m => m.Payload.Contains("LastWill")), TimeSpan.FromSeconds(15), "last will delivered");
    }

    [Fact]
    public async Task Graceful_disconnect_does_not_publish_the_last_will()
    {
        await using var subscriber = await TestSubscriber.ConnectAsync(infra, "factory/F1/L1/BRK-4/status");
        await using var device = MqttFactory().Create(Info("BRK-4"));
        await device.ConnectAsync(CancellationToken.None);
        await device.DisconnectAsync(graceful: true, CancellationToken.None);
        await Task.Delay(2000);
        Assert.DoesNotContain(subscriber.Messages, m => m.Payload.Contains("LastWill"));
    }

    [Fact]
    public async Task Amqp_commands_are_confirmed_and_routed_while_unroutable_messages_fail()
    {
        await using var amqp = Amqp();
        await using var publisher = new AmqpPublisher(amqp, NullLogger<AmqpPublisher>.Instance);
        await using var channel = await amqp.CreateChannelAsync(false, CancellationToken.None);
        await AmqpTopologyInitializer.DeclareAsync(channel, CancellationToken.None);
        await channel.QueuePurgeAsync(AmqpTopology.WorkerCommandsQueue);

        var runId = Guid.NewGuid();
        var envelope = MessageEnvelope.Create(MessageTypes.StopSimulation, runId, new { runId }, DateTimeOffset.UtcNow);
        await publisher.PublishAsync(AmqpTopology.CommandsExchange, AmqpTopology.StopRoutingKey, envelope, CancellationToken.None);

        var got = await channel.BasicGetAsync(AmqpTopology.WorkerCommandsQueue, autoAck: true);
        Assert.NotNull(got);
        Assert.Equal(envelope.MessageId, got!.BasicProperties.MessageId);
        Assert.Equal(runId, JsonSerializer.Deserialize<JsonElement>(got.Body.Span).GetProperty("runId").GetGuid());

        await Assert.ThrowsAnyAsync<PublishException>(() => // PublishReturnException: 312 NO_ROUTE
            publisher.PublishAsync(AmqpTopology.CommandsExchange, "nobody.listens", envelope, CancellationToken.None));
    }
}

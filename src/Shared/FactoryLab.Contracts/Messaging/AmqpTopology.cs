namespace FactoryLab.Contracts.Messaging;

/// <summary>Names of AMQP exchanges, queues and routing keys. Single source of truth for API and Worker.</summary>
public static class AmqpTopology
{
    public const string CommandsExchange = "factorylab.commands";      // direct
    public const string EventsExchange = "factorylab.events";          // topic
    public const string DeadLetterExchange = "factorylab.dlx";         // direct
    public const string MqttExchange = "amq.topic";                    // RabbitMQ MQTT plugin default

    public const string WorkerCommandsQueue = "factorylab.worker.commands";
    public const string ApiEventsQueue = "factorylab.api.events";
    public const string ApiMonitoringQueue = "factorylab.api.monitoring";
    public const string WorkerCommandsDlq = "factorylab.worker.commands.dlq";
    public const string ApiEventsDlq = "factorylab.api.events.dlq";

    public const string StartRoutingKey = "simulation.start";
    public const string StopRoutingKey = "simulation.stop";

    /// <summary>Bounded redelivery before a message is dead-lettered (quorum queue x-delivery-limit).</summary>
    public const int DeliveryLimit = 5;

    /// <summary>Upper bound of buffered monitoring messages (drop-head overflow).</summary>
    public const int MonitoringQueueMaxLength = 10_000;

    public static string EventRoutingKey(string eventType) => eventType switch
    {
        MessageTypes.WorkerHeartbeat => "worker.heartbeat",
        _ => $"simulation.{eventType}",
    };

    /// <summary>MQTT topics are mapped by RabbitMQ to routing keys by replacing '/' with '.'.</summary>
    public static readonly string[] MonitoringBindings =
    [
        "factory.*.*.*.telemetry",
        "factory.*.*.*.status",
        "factory.*.*.*.alarm",
    ];
}

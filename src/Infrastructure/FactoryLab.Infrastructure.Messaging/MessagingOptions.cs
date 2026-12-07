namespace FactoryLab.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string Section = "RabbitMq";
    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "factorylab";
    public string Password { get; set; } = "";
    public string VirtualHost { get; set; } = "/";
    public string ClientName { get; set; } = "factorylab";
}

public sealed class MqttOptions
{
    public const string Section = "Mqtt";
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
    public string UserName { get; set; } = "factorylab";
    public string Password { get; set; } = "";
    /// <summary>"3.1.1" or "5.0".</summary>
    public string ProtocolVersion { get; set; } = "3.1.1";
    public int KeepAliveSeconds { get; set; } = 30;
    public int ConnectTimeoutSeconds { get; set; } = 10;
    /// <summary>External brokers are disabled by default to avoid arbitrary network probing.</summary>
    public bool ExternalBrokerEnabled { get; set; }
    /// <summary>Hosts allowed when <see cref="ExternalBrokerEnabled"/> is false. Empty = <see cref="DefaultAllowedHosts"/>.</summary>
    public List<string> AllowedHosts { get; set; } = [];
    public static readonly string[] DefaultAllowedHosts = ["localhost", "127.0.0.1", "rabbitmq"];
    /// <summary>When true (external broker without AMQP bridge) API monitoring is not available via AMQP.</summary>
    public bool BrokerSupportsAmqpBridge { get; set; } = true;

    public void EnsureHostAllowed()
    {
        if (ExternalBrokerEnabled) return;
        IEnumerable<string> allowed = AllowedHosts.Count > 0 ? AllowedHosts : DefaultAllowedHosts;
        if (!allowed.Contains(Host, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"MQTT host '{Host}' is not in Mqtt:AllowedHosts and Mqtt:ExternalBrokerEnabled is false. " +
                "Add the host to the allowlist explicitly to use an external broker.");
    }
}

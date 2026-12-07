using FactoryLab.Simulation.Core.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace FactoryLab.Infrastructure.Messaging.Mqtt;

/// <summary>One MQTTnet client per virtual device, with a retained Last Will on the device status topic.</summary>
public sealed class MqttDeviceConnection : IDeviceConnection
{
    private readonly DeviceConnectionInfo _info;
    private readonly MqttOptions _options;
    private readonly MqttClientFactory _factory;
    private readonly ILogger _logger;
    private IMqttClient? _client;

    public MqttDeviceConnection(DeviceConnectionInfo info, MqttOptions options, MqttClientFactory factory, ILogger logger)
    {
        _info = info;
        _options = options;
        _factory = factory;
        _logger = logger;
    }

    public bool IsConnected => _client?.IsConnected == true;

    private MqttProtocolVersion Protocol => _options.ProtocolVersion == "5.0" ? MqttProtocolVersion.V500 : MqttProtocolVersion.V311;

    public async Task ConnectAsync(CancellationToken ct)
    {
        if (IsConnected) return;
        if (_client is not null) { _client.Dispose(); _client = null; }

        var options = _factory.CreateClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            .WithClientId(_info.ClientId)
            .WithCredentials(_options.UserName, _options.Password)
            .WithProtocolVersion(Protocol)
            .WithCleanSession(true)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(_options.KeepAliveSeconds))
            .WithTimeout(TimeSpan.FromSeconds(_options.ConnectTimeoutSeconds))
            .WithWillTopic(_info.WillTopic)
            .WithWillPayload(_info.WillPayload)
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithWillRetain(true)
            .Build();

        var client = _factory.CreateMqttClient();
        await client.ConnectAsync(options, ct).ConfigureAwait(false);
        _client = client;
        _logger.LogDebug("MQTT client {ClientId} connected", _info.ClientId);
    }

    public async Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, int qos, bool retain, CancellationToken ct)
    {
        var client = _client ?? throw new InvalidOperationException("MQTT client is not connected.");
        var builder = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload.ToArray())
            .WithQualityOfServiceLevel(qos == 0 ? MqttQualityOfServiceLevel.AtMostOnce : MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(retain);
        // Content type is an MQTT 5 property; MQTTnet rejects it on 3.1.1 connections.
        if (Protocol == MqttProtocolVersion.V500) builder.WithContentType("application/json");
        var message = builder.Build();
        var result = await client.PublishAsync(message, ct).ConfigureAwait(false);
        if (!result.IsSuccess) throw new InvalidOperationException($"MQTT publish to {topic} failed: {result.ReasonCode} {result.ReasonString}");
    }

    public async Task DisconnectAsync(bool graceful, CancellationToken ct)
    {
        var client = _client;
        if (client is null) return;
        _client = null;
        try
        {
            if (graceful && client.IsConnected)
                await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().WithReason(MqttClientDisconnectOptionsReason.NormalDisconnection).Build(), ct).ConfigureAwait(false);
            else if (!graceful && client.IsConnected && Protocol == MqttProtocolVersion.V500)
                await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().WithReason(MqttClientDisconnectOptionsReason.DisconnectWithWillMessage).Build(), ct).ConfigureAwait(false);
            // MQTT 3.1.1: disposing without DISCONNECT closes the socket abruptly so the broker publishes the Last Will.
        }
        finally { client.Dispose(); }
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        _client = null;
        return ValueTask.CompletedTask;
    }
}

public sealed class MqttDeviceConnectionFactory : IDeviceConnectionFactory
{
    private readonly MqttOptions _options;
    private readonly ILoggerFactory _loggers;
    private readonly MqttClientFactory _factory = new();

    public MqttDeviceConnectionFactory(IOptions<MqttOptions> options, ILoggerFactory loggers)
    {
        _options = options.Value;
        _options.EnsureHostAllowed();
        _loggers = loggers;
    }

    public IDeviceConnection Create(DeviceConnectionInfo info) =>
        new MqttDeviceConnection(info, _options, _factory, _loggers.CreateLogger<MqttDeviceConnection>());
}

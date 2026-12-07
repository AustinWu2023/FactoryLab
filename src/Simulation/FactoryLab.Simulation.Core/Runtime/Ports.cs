namespace FactoryLab.Simulation.Core.Runtime;

/// <summary>Connection parameters of one virtual device (one MQTT client per device by default).</summary>
public sealed record DeviceConnectionInfo(
    Guid RunId, string DeviceCode, string ClientId, string WillTopic, byte[] WillPayload, int Qos);

/// <summary>Port implemented by the MQTT adapter (Infrastructure.Messaging) and by test fakes.</summary>
public interface IDeviceConnection : IAsyncDisposable
{
    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken ct);
    Task PublishAsync(string topic, ReadOnlyMemory<byte> payload, int qos, bool retain, CancellationToken ct);
    /// <param name="graceful">false = drop the network connection without DISCONNECT so the broker publishes the Last Will.</param>
    Task DisconnectAsync(bool graceful, CancellationToken ct);
}

public interface IDeviceConnectionFactory
{
    IDeviceConnection Create(DeviceConnectionInfo info);
}

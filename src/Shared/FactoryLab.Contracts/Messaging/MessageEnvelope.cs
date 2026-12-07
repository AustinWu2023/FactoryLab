using System.Text.Json;

namespace FactoryLab.Contracts.Messaging;

/// <summary>AMQP envelope shared by commands and events.</summary>
public sealed record MessageEnvelope(
    string MessageId,
    string CorrelationId,
    Guid RunId,
    int SchemaVersion,
    DateTimeOffset Timestamp,
    string Type,
    JsonElement Payload)
{
    public const int CurrentSchemaVersion = 1;

    public static MessageEnvelope Create<T>(string type, Guid runId, T payload, DateTimeOffset timestamp,
        string? correlationId = null, string? messageId = null) =>
        new(messageId ?? Guid.NewGuid().ToString("N"),
            correlationId ?? runId.ToString("N"),
            runId,
            CurrentSchemaVersion,
            timestamp,
            type,
            JsonSerializer.SerializeToElement(payload, FactoryLabJson.Options));

    public T GetPayload<T>() =>
        Payload.Deserialize<T>(FactoryLabJson.Options)
        ?? throw new InvalidOperationException($"Envelope {MessageId} payload is not a {typeof(T).Name}.");
}

public static class MessageTypes
{
    public const string StartSimulation = "StartSimulation";
    public const string StopSimulation = "StopSimulation";
    public const string SimulationStarted = "SimulationStarted";
    public const string SimulationProgress = "SimulationProgress";
    public const string SimulationCompleted = "SimulationCompleted";
    public const string SimulationStopped = "SimulationStopped";
    public const string SimulationFailed = "SimulationFailed";
    public const string WorkerHeartbeat = "WorkerHeartbeat";
}

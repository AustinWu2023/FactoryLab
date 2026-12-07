using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Modules.Simulation.Domain;
using FactoryLab.Modules.Simulation.Infrastructure;

namespace FactoryLab.Modules.Simulation.Messaging;

/// <summary>Adds an outbox row to the current DbContext so it commits in the same transaction as the run change.</summary>
internal static class OutboxWriter
{
    public static void Add(SimulationDbContext db, string exchange, string routingKey, MessageEnvelope envelope, DateTimeOffset now) =>
        db.OutboxMessages.Add(new OutboxMessage
        {
            Id = Guid.NewGuid(),
            RunId = envelope.RunId,
            MessageId = envelope.MessageId,
            Type = envelope.Type,
            Exchange = exchange,
            RoutingKey = routingKey,
            Payload = JsonSerializer.Serialize(envelope, FactoryLabJson.Options),
            CreatedAt = now,
            NextAttemptAt = now,
        });
}

/// <summary>Wakes the dispatcher right after a commit instead of waiting for the next poll.</summary>
internal sealed class OutboxSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try { if (_signal.CurrentCount == 0) _signal.Release(); } catch (SemaphoreFullException) { }
    }

    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}

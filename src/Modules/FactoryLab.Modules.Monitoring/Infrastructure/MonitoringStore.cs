using System.Collections.Concurrent;
using System.Text.Json;
using FactoryLab.Contracts.Api;
using FactoryLab.Modules.Monitoring.Domain;

namespace FactoryLab.Modules.Monitoring.Infrastructure;

/// <summary>
/// Latest state per device, fed by the monitoring queue. Bounded (max keys) and order-aware: within the same run a
/// message only applies if its sequence is newer, so duplicates and out-of-order deliveries never regress the view.
/// </summary>
internal sealed class MonitoringStore
{
    public const int MaxDevices = 10_000;

    private readonly ConcurrentDictionary<string, DeviceSnapshot> _snapshots = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _dirty = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private long _ignored;
    private long _received;

    public long Received => Interlocked.Read(ref _received);
    public long Ignored => Interlocked.Read(ref _ignored);

    /// <param name="routingKey">AMQP routing key mapped from the MQTT topic: factory.{factory}.{line}.{device}.{kind}.</param>
    public bool Apply(string routingKey, ReadOnlySpan<byte> body, DateTimeOffset receivedAt)
    {
        Interlocked.Increment(ref _received);
        var parts = routingKey.Split('.');
        if (parts.Length != 5 || parts[0] != "factory") { Interlocked.Increment(ref _ignored); return false; }
        var (factory, line, device, kind) = (parts[1], parts[2], parts[3], parts[4]);

        JsonElement root;
        try { root = JsonDocument.Parse(body.ToArray()).RootElement; }
        catch (JsonException) { Interlocked.Increment(ref _ignored); return false; }
        if (root.ValueKind != JsonValueKind.Object) { Interlocked.Increment(ref _ignored); return false; }

        var runId = Str(root, "runId");
        long? sequence = root.TryGetProperty("sequence", out var seq) && seq.TryGetInt64(out var s) ? s : null;
        DateTimeOffset? timestamp = root.TryGetProperty("timestamp", out var ts) && ts.TryGetDateTimeOffset(out var t) ? t : null;
        var key = $"{factory}/{line}/{device}";

        lock (_gate)
        {
            if (!_snapshots.TryGetValue(key, out var current))
            {
                if (_snapshots.Count >= MaxDevices) { Interlocked.Increment(ref _ignored); return false; }
                current = new DeviceSnapshot { DeviceKey = key, FactoryCode = factory, LineCode = line, DeviceCode = device };
            }
            else
            {
                var sameRun = current.RunId == runId;
                if (sameRun && sequence is not null && sequence <= current.Sequence) { Interlocked.Increment(ref _ignored); return false; }
                if (!sameRun && runId is not null && current.Timestamp is { } prev && timestamp is { } now && now < prev)
                {
                    Interlocked.Increment(ref _ignored); // a late message from an older run
                    return false;
                }
            }

            var updated = Clone(current);
            if (sequence is null)
            {
                // Last Will (no sequence): connection state only.
                updated.Connection = Str(root, "connection") ?? updated.Connection;
                if (runId is not null) updated.RunId = runId;
            }
            else
            {
                if (runId != updated.RunId) { updated.RunId = runId; updated.MessageCount = 0; }
                updated.Sequence = sequence.Value;
                updated.Status = Str(root, "status") ?? updated.Status;
                if (Str(root, "connection") is { } connection) updated.Connection = connection;
                else if (kind == "telemetry") updated.Connection = "Connected";
                if (kind == "telemetry" && root.TryGetProperty("data", out var data)) updated.Data = data.GetRawText();
                updated.Timestamp = timestamp ?? updated.Timestamp;
            }
            updated.LastMessageKind = kind;
            updated.ReceivedAt = receivedAt;
            updated.MessageCount++;
            _snapshots[key] = updated;
            _dirty[key] = 0;
            return true;
        }
    }

    public void Load(IEnumerable<DeviceSnapshot> snapshots)
    {
        foreach (var s in snapshots.Take(MaxDevices)) _snapshots[s.DeviceKey] = s;
    }

    public IReadOnlyList<DeviceSnapshot> TakeDirty()
    {
        var keys = _dirty.Keys.ToList();
        var list = new List<DeviceSnapshot>(keys.Count);
        foreach (var key in keys)
            if (_dirty.TryRemove(key, out _) && _snapshots.TryGetValue(key, out var s)) list.Add(s);
        return list;
    }

    public IReadOnlyList<DeviceSnapshotDto> Query(string? runId = null) =>
        _snapshots.Values.Where(s => runId is null || s.RunId == runId).OrderBy(s => s.DeviceKey, StringComparer.Ordinal).Select(ToDto).ToList();

    public static DeviceSnapshotDto ToDto(DeviceSnapshot s) => new(
        s.DeviceKey, s.FactoryCode, s.LineCode, s.DeviceCode, s.RunId, s.Sequence, s.Status, s.Connection, s.LastMessageKind,
        s.Data is null ? null : JsonDocument.Parse(s.Data).RootElement.Clone(), s.Timestamp, s.ReceivedAt, s.MessageCount);

    private static string? Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DeviceSnapshot Clone(DeviceSnapshot s) => new()
    {
        DeviceKey = s.DeviceKey, FactoryCode = s.FactoryCode, LineCode = s.LineCode, DeviceCode = s.DeviceCode, RunId = s.RunId,
        Sequence = s.Sequence, Status = s.Status, Connection = s.Connection, LastMessageKind = s.LastMessageKind, Data = s.Data,
        Timestamp = s.Timestamp, ReceivedAt = s.ReceivedAt, MessageCount = s.MessageCount,
    };
}

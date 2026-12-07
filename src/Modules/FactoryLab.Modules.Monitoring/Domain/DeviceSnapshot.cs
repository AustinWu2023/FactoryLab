namespace FactoryLab.Modules.Monitoring.Domain;

/// <summary>Latest known state of one device topic (persisted summary; not a time-series store).</summary>
internal sealed class DeviceSnapshot
{
    public string DeviceKey { get; set; } = "";
    public string FactoryCode { get; set; } = "";
    public string LineCode { get; set; } = "";
    public string DeviceCode { get; set; } = "";
    public string? RunId { get; set; }
    public long Sequence { get; set; }
    public string? Status { get; set; }
    public string? Connection { get; set; }
    public string LastMessageKind { get; set; } = "";
    public string? Data { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public long MessageCount { get; set; }
}

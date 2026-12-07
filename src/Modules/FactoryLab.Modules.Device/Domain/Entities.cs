using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Modules.Device.Domain;

internal sealed class DeviceEntity
{
    public Guid Id { get; set; }
    /// <summary>Cross-module references (factory/template) are validated through Contracts; no cross-schema FK.</summary>
    public Guid StationId { get; set; }
    public Guid LineId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid TemplateVersionId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public DeviceType Type { get; set; }
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public uint RowVersion { get; set; }
    public DeviceConfig Config { get; set; } = new();
}

/// <summary>Publishing settings (1:1 with device).</summary>
internal sealed class DeviceConfig
{
    public Guid DeviceId { get; set; }
    public int PublishIntervalMs { get; set; } = 1000;
    public string TopicTemplate { get; set; } = DeviceSimulationConfig.DefaultTopicTemplate;
    public int Qos { get; set; } = 1;
    public int CycleTimeMs { get; set; } = 10_000;
    public int PartsPerCycle { get; set; } = 1;
    public int? TargetPartCount { get; set; }
}

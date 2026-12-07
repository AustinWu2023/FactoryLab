using FactoryLab.Contracts.Simulation;
using FactoryLab.SharedKernel;

namespace FactoryLab.Simulation.Core.Validation;

public static class DeviceSettingsValidator
{
    /// <summary>The engine advances virtual time in fixed ticks; intervals must be multiples of it.</summary>
    public const int TickMs = SimulationLimits.MinPublishIntervalMs;

    public static ValidationErrors Validate(string? code, int publishIntervalMs, string? topicTemplate, int qos,
        int cycleTimeMs, int partsPerCycle, int? targetPartCount)
    {
        var e = new ValidationErrors();
        if (!TopicSafeCode.IsValid(code)) e.Add("code", TopicSafeCode.Rule);
        if (publishIntervalMs < SimulationLimits.MinPublishIntervalMs || publishIntervalMs > 3_600_000)
            e.Add("publishIntervalMs", $"publishIntervalMs 必須介於 {SimulationLimits.MinPublishIntervalMs} 與 3600000。");
        else if (publishIntervalMs % TickMs != 0) e.Add("publishIntervalMs", $"publishIntervalMs 必須是 {TickMs} 的倍數。");
        if (qos == 2) e.Add("qos", "RabbitMQ MQTT 不支援 QoS 2，請使用 0 或 1。");
        else if (!SimulationLimits.SupportedQos.Contains(qos)) e.Add("qos", "qos 只允許 0 或 1。");
        if (topicTemplate is not null && TopicTemplate.Validate(topicTemplate) is { } topicError) e.Add("topicTemplate", topicError);
        if (cycleTimeMs < TickMs || cycleTimeMs > 86_400_000) e.Add("cycleTimeMs", $"cycleTimeMs 必須介於 {TickMs} 與 86400000。");
        else if (cycleTimeMs % TickMs != 0) e.Add("cycleTimeMs", $"cycleTimeMs 必須是 {TickMs} 的倍數。");
        if (partsPerCycle is < 0 or > 10_000) e.Add("partsPerCycle", "partsPerCycle 必須介於 0 與 10000。");
        if (targetPartCount is <= 0) e.Add("targetPartCount", "targetPartCount 必須大於 0（或留空）。");
        return e;
    }
}

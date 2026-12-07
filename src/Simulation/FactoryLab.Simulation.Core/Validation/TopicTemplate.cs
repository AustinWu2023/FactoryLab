using FactoryLab.Contracts.Simulation;
using FactoryLab.SharedKernel;

namespace FactoryLab.Simulation.Core.Validation;

/// <summary>MQTT base topic template; the message kind (telemetry/status/...) is appended as the last level.</summary>
public static class TopicTemplate
{
    public const string FactoryPlaceholder = "{factoryId}";
    public const string LinePlaceholder = "{lineId}";
    public const string DevicePlaceholder = "{deviceId}";
    private static readonly string[] Placeholders = [FactoryPlaceholder, LinePlaceholder, DevicePlaceholder];
    private const int MaxLevels = 8;

    public static string? Validate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template)) return "topicTemplate 不可為空。";
        var levels = template.Split('/');
        if (levels.Length > MaxLevels) return $"topicTemplate 最多 {MaxLevels} 層。";
        if (!template.Contains(DevicePlaceholder, StringComparison.Ordinal)) return "topicTemplate 必須包含 {deviceId}，以確保每台設備 topic 唯一。";
        foreach (var level in levels)
        {
            if (Placeholders.Contains(level)) continue;
            if (!TopicSafeCode.IsValid(level))
                return $"topicTemplate 層級 '{level}' 無效：{TopicSafeCode.Rule} 佔位符僅支援 {string.Join(", ", Placeholders)}（需獨立成一層）。";
        }
        return null;
    }

    public static string BuildBase(string template, string factoryCode, string lineCode, string deviceCode) =>
        template.Replace(FactoryPlaceholder, factoryCode, StringComparison.Ordinal)
                .Replace(LinePlaceholder, lineCode, StringComparison.Ordinal)
                .Replace(DevicePlaceholder, deviceCode, StringComparison.Ordinal);

    public static string Suffix(MessageKind kind) => kind switch
    {
        MessageKind.Telemetry => "telemetry",
        MessageKind.Status => "status",
        MessageKind.Alarm => "alarm",
        MessageKind.Heartbeat => "heartbeat",
        MessageKind.Production => "production",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

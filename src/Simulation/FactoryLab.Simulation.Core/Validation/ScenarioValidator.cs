using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Validation;

public static class ScenarioValidator
{
    public const int MaxSteps = 500;
    public const int MaxOutOfOrderWindow = 20;
    public const int MaxDropCount = 1000;

    private static readonly ScenarioAction[] MessageShaping =
        [ScenarioAction.DropMessages, ScenarioAction.DuplicateMessage, ScenarioAction.OutOfOrder];

    /// <param name="knownDeviceCodes">When provided, every step must target one of these codes.</param>
    public static ValidationErrors Validate(int durationSeconds, IReadOnlyList<ScenarioStepConfig>? steps,
        IReadOnlySet<string>? knownDeviceCodes = null)
    {
        var e = new ValidationErrors();
        if (durationSeconds < 1 || durationSeconds > SimulationLimits.MaxDurationSeconds)
            e.Add("durationSeconds", $"durationSeconds 必須介於 1 與 {SimulationLimits.MaxDurationSeconds}。");
        steps ??= [];
        if (steps.Count > MaxSteps) e.Add("steps", $"steps 不可超過 {MaxSteps} 個。");

        for (var i = 0; i < steps.Count; i++)
        {
            var s = steps[i];
            var key = $"steps[{i}]";
            if (s is null) { e.Add(key, "step 不可為 null。"); continue; }
            if (s.AtSeconds < 0 || s.AtSeconds >= durationSeconds) e.Add($"{key}.atSeconds", "atSeconds 必須介於 0 與 durationSeconds-1。");
            if (string.IsNullOrWhiteSpace(s.DeviceCode)) e.Add($"{key}.deviceCode", "deviceCode 必填。");
            else if (knownDeviceCodes is not null && !knownDeviceCodes.Contains(s.DeviceCode))
                e.Add($"{key}.deviceCode", $"找不到設備 '{s.DeviceCode}'。");
            if (s.DurationSeconds is { } d && (d < 1 || s.AtSeconds + d > durationSeconds))
                e.Add($"{key}.durationSeconds", "durationSeconds 必須 ≥ 1 且不可超出劇本時間範圍。");

            switch (s.Action)
            {
                case ScenarioAction.Disconnect:
                    if (s.DurationSeconds is null) e.Add($"{key}.durationSeconds", "Disconnect 需要 durationSeconds。");
                    break;
                case ScenarioAction.DropMessages when s.Count is { } c && (c < 1 || c > MaxDropCount):
                    e.Add($"{key}.count", $"DropMessages count 必須介於 1 與 {MaxDropCount}。");
                    break;
                case ScenarioAction.OutOfOrder when s.Count is { } c && (c < 2 || c > MaxOutOfOrderWindow):
                    e.Add($"{key}.count", $"OutOfOrder count（緩衝視窗）必須介於 2 與 {MaxOutOfOrderWindow}。");
                    break;
                case ScenarioAction.SensorSpike:
                    if (string.IsNullOrWhiteSpace(s.Field)) e.Add($"{key}.field", "SensorSpike 需要 field。");
                    if (s.Magnitude is null or 0) e.Add($"{key}.magnitude", "SensorSpike 需要非 0 的 magnitude。");
                    break;
            }
            if (!Enum.IsDefined(s.Action)) e.Add($"{key}.action", $"不支援的 action '{s.Action}'。");
        }

        // Mutual exclusion rules (per device).
        foreach (var group in steps.Where(s => s is not null && !string.IsNullOrWhiteSpace(s.DeviceCode)).GroupBy(s => s.DeviceCode))
        {
            var disconnects = group.Where(s => s.Action == ScenarioAction.Disconnect)
                .Select(s => (Start: s.AtSeconds, End: s.AtSeconds + (s.DurationSeconds ?? 0))).OrderBy(w => w.Start).ToList();
            for (var i = 1; i < disconnects.Count; i++)
                if (disconnects[i].Start < disconnects[i - 1].End)
                    e.Add("steps", $"設備 '{group.Key}' 的 Disconnect 時間區間重疊。");

            foreach (var at in group.Where(s => MessageShaping.Contains(s.Action)).GroupBy(s => s.AtSeconds).Where(g => g.Count() > 1))
                e.Add("steps", $"設備 '{group.Key}' 在第 {at.Key} 秒有多個訊息塑形動作（Drop/Duplicate/OutOfOrder 互斥）。");

            foreach (var s in group.Where(s => s.Action == ScenarioAction.OutOfOrder))
                if (disconnects.Any(w => s.AtSeconds >= w.Start && s.AtSeconds < w.End))
                    e.Add("steps", $"設備 '{group.Key}' 在離線期間（第 {s.AtSeconds} 秒）不可設定 OutOfOrder。");
        }
        return e;
    }

    /// <summary>Deterministic execution order: by time, then by declaration order.</summary>
    public static IReadOnlyList<ScenarioStepConfig> Order(IReadOnlyList<ScenarioStepConfig> steps) =>
        steps.Select((s, i) => (s, i)).OrderBy(x => x.s.AtSeconds).ThenBy(x => x.i).Select(x => x.s).ToList();
}

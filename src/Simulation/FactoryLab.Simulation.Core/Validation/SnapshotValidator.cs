using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Simulation.Core.Validation;

/// <summary>Full validation of an immutable run snapshot (used by the API before dispatch and by the Worker on receipt).</summary>
public static class SnapshotValidator
{
    public static ValidationErrors Validate(SimulationConfigSnapshot snapshot, int maxDevices = SimulationLimits.MaxDevices)
    {
        var e = new ValidationErrors();
        if (snapshot.RunId == Guid.Empty) e.Add("runId", "runId 必填。");
        if (snapshot.Devices is not { Count: > 0 }) { e.Add("devices", "至少需要一台啟用的設備。"); return e; }
        if (snapshot.Devices.Count > maxDevices) e.Add("devices", $"設備數 {snapshot.Devices.Count} 超過上限 {maxDevices}。");

        var codes = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < snapshot.Devices.Count; i++)
        {
            var d = snapshot.Devices[i];
            var key = $"devices[{i}]";
            if (!codes.Add(d.DeviceCode)) e.Add(key, $"同一次執行中設備代碼 '{d.DeviceCode}' 重複（劇本以代碼指定設備）。");
            e.Merge(DeviceSettingsValidator.Validate(d.DeviceCode, d.PublishIntervalMs, d.TopicTemplate, d.Qos, d.CycleTimeMs, d.PartsPerCycle, d.TargetPartCount), key + ".");
            if (!SharedKernel.TopicSafeCode.IsValid(d.FactoryCode)) e.Add($"{key}.factoryCode", SharedKernel.TopicSafeCode.Rule);
            if (!SharedKernel.TopicSafeCode.IsValid(d.LineCode)) e.Add($"{key}.lineCode", SharedKernel.TopicSafeCode.Rule);
            e.Merge(FieldDefinitionValidator.Validate(d.Fields), key + ".");
        }
        e.Merge(ScenarioValidator.Validate(snapshot.DurationSeconds, snapshot.Steps, codes));
        foreach (var spike in snapshot.Steps.Where(s => s.Action == ScenarioAction.SensorSpike))
        {
            var device = snapshot.Devices.FirstOrDefault(d => d.DeviceCode == spike.DeviceCode);
            if (device is not null && device.Fields.All(f => f.Name != spike.Field))
                e.Add("steps", $"SensorSpike 欄位 '{spike.Field}' 不存在於設備 '{spike.DeviceCode}'。");
        }
        return e;
    }
}

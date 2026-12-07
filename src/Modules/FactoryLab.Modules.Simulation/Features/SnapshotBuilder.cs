using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.SharedKernel;
using FactoryLab.Simulation.Core.Validation;
using Microsoft.Extensions.Options;

namespace FactoryLab.Modules.Simulation.Features;

/// <summary>Builds the immutable configuration snapshot for a run from other modules' public contracts.</summary>
internal sealed class SnapshotBuilder(
    IDeviceQueries devices, IFactoryHierarchyQueries factories, ITemplateQueries templates, IScenarioQueries scenarios,
    IOptions<SimulationOptions> options)
{
    public async Task<SimulationConfigSnapshot> BuildAsync(Guid runId, StartSimulationRunRequest req, CancellationToken ct)
    {
        ScenarioInfo? scenario = null;
        if (req.ScenarioId is { } scenarioId)
            scenario = await scenarios.GetAsync(scenarioId, ct) ?? throw Invalid("scenarioId", $"找不到劇本 '{scenarioId}'。");

        IReadOnlyList<DeviceInfo> selected;
        if (req.DeviceIds is { Count: > 0 } ids)
        {
            var distinct = ids.Distinct().ToList();
            selected = await devices.GetDevicesAsync(distinct, enabledOnly: false, ct);
            var missing = distinct.Except(selected.Select(d => d.Id)).ToList();
            if (missing.Count > 0) throw Invalid("deviceIds", $"找不到設備：{string.Join(", ", missing)}。");
            var disabled = selected.Where(d => !d.Enabled).Select(d => d.Code).ToList();
            if (disabled.Count > 0) throw Invalid("deviceIds", $"設備已停用：{string.Join(", ", disabled)}。");
        }
        else
        {
            selected = await devices.GetDevicesAsync(null, enabledOnly: true, ct);
        }
        if (selected.Count == 0) throw Invalid("deviceIds", "沒有可模擬的已啟用設備。");
        if (selected.Count > options.Value.MaxDevices) throw Invalid("deviceIds", $"設備數 {selected.Count} 超過上限 {options.Value.MaxDevices}。");

        var stations = await factories.GetStationPathsAsync(selected.Select(d => d.StationId).Distinct().ToList(), ct);
        var versions = await templates.GetVersionsAsync(selected.Select(d => d.TemplateVersionId).Distinct().ToList(), ct);

        var configs = new List<DeviceSimulationConfig>(selected.Count);
        foreach (var d in selected)
        {
            if (!stations.TryGetValue(d.StationId, out var station)) throw Invalid("deviceIds", $"設備 '{d.Code}' 的工作站不存在。");
            if (!versions.TryGetValue(d.TemplateVersionId, out var version)) throw Invalid("deviceIds", $"設備 '{d.Code}' 的模板版本不存在。");
            configs.Add(new DeviceSimulationConfig
            {
                DeviceId = d.Id, DeviceCode = d.Code, DeviceType = d.Type, FactoryCode = station.FactoryCode, LineCode = station.LineCode,
                PublishIntervalMs = d.PublishIntervalMs, TopicTemplate = d.TopicTemplate, Qos = d.Qos, CycleTimeMs = d.CycleTimeMs,
                PartsPerCycle = d.PartsPerCycle, TargetPartCount = d.TargetPartCount, TemplateVersionId = version.Id, Fields = version.Fields,
            });
        }

        var snapshot = new SimulationConfigSnapshot
        {
            RunId = runId,
            Seed = req.Seed ?? scenario?.Seed ?? Random.Shared.Next(1, int.MaxValue),
            DurationSeconds = req.DurationSeconds ?? scenario?.DurationSeconds ?? options.Value.DefaultDurationSeconds,
            ScenarioId = scenario?.Id,
            Devices = configs,
            Steps = scenario?.Steps ?? [],
        };
        var errors = SnapshotValidator.Validate(snapshot, options.Value.MaxDevices);
        if (!errors.IsValid) throw new BusinessRuleException("模擬設定無效。", errors.ToDictionary());
        return snapshot;
    }

    private static BusinessRuleException Invalid(string key, string message) =>
        new(message, new Dictionary<string, string[]> { [key] = [message] });
}

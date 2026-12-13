using System.ComponentModel;
using System.Text.Json;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Simulation;

namespace FactoryLab.Assistant.Tools;

/// <summary>
/// Read-only tools the model can call. Results are trimmed to the fields that answer questions,
/// so a local model gets small, unambiguous JSON instead of raw API payloads.
/// </summary>
public sealed class DeviceTools(FactoryLabReadClient api, TimeProvider time)
{
    public const int MaxRuns = 20;

    [Description("列出所有工廠，以及每座工廠底下的產線與工作站（代碼與名稱）。")]
    public async Task<IReadOnlyList<FactoryInfo>> ListFactories(CancellationToken ct = default)
    {
        var tree = await api.GetFactoryTreeAsync(ct);
        return tree.Select(f => new FactoryInfo(f.Code, f.Name,
            f.Lines.Select(l => new LineInfo(l.Code, l.Name, l.Stations.Select(s => new StationInfo(s.Code, s.Name)).ToList())).ToList()))
            .ToList();
    }

    [Description("列出設備清單，可依類型、工廠代碼、產線代碼篩選。回傳每台設備的代碼、名稱、類型、是否啟用與所在位置。")]
    public async Task<DeviceList> ListDevices(
        [Description("設備類型：Cnc、Plc 或 Sensor；不填則不限")] DeviceType? type = null,
        [Description("工廠代碼；不填則不限")] string? factoryCode = null,
        [Description("產線代碼；不填則不限")] string? lineCode = null,
        [Description("true 時只列出已啟用的設備")] bool enabledOnly = false,
        CancellationToken ct = default)
    {
        var (devices, locations) = await LoadDevicesAsync(ct);
        var items = devices
            .Select(d => (Device: d, Location: locations.GetValueOrDefault(d.StationId)))
            .Where(x => type is null || x.Device.Type == type)
            .Where(x => !enabledOnly || x.Device.Enabled)
            .Where(x => Matches(factoryCode, x.Location?.FactoryCode))
            .Where(x => Matches(lineCode, x.Location?.LineCode))
            .OrderBy(x => x.Device.Code, StringComparer.OrdinalIgnoreCase)
            .Select(x => new DeviceSummary(x.Device.Code, x.Device.Name, x.Device.Type, x.Device.Enabled, x.Location))
            .ToList();
        return new DeviceList(items.Count, items);
    }

    [Description("查詢單一設備的完整設定與最新即時數據（狀態、連線、最後一筆遙測值）。")]
    public async Task<DeviceDetail> GetDevice(
        [Description("設備代碼，例如 CNC-001")] string deviceCode,
        CancellationToken ct = default)
    {
        var (devices, locations) = await LoadDevicesAsync(ct);
        var device = devices.FirstOrDefault(d => string.Equals(d.Code, deviceCode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (device is null)
        {
            return new DeviceDetail(Found: false, Message: $"找不到代碼為「{deviceCode}」的設備。現有設備代碼：{string.Join("、", devices.Select(d => d.Code))}",
                null, null, null, null, null);
        }

        var snapshots = await api.GetSnapshotsAsync(ct);
        var latest = snapshots
            .Where(s => string.Equals(s.DeviceCode, device.Code, StringComparison.OrdinalIgnoreCase))
            .MaxBy(s => s.ReceivedAt);

        return new DeviceDetail(
            Found: true,
            Message: latest is null ? "此設備目前沒有任何即時數據（可能尚未參與任何模擬執行）。" : null,
            new DeviceSummary(device.Code, device.Name, device.Type, device.Enabled, locations.GetValueOrDefault(device.StationId)),
            new PublishSettings(device.PublishIntervalMs, device.TopicTemplate, device.Qos, device.CycleTimeMs, device.PartsPerCycle, device.TargetPartCount),
            Local(device.CreatedAt),
            Local(device.UpdatedAt),
            latest is null ? null : ToLive(latest));
    }

    [Description("查詢設備的即時狀態（最近一次收到的 MQTT 遙測）：機台狀態 status（Idle、Running、Alarm、Maintenance、Completed）、" +
                 "連線狀態 connection（Connected、Connecting、Disconnected）與最新數值。可指定設備代碼，或依連線狀態、機台狀態篩選；" +
                 "「斷線」就是 connection = Disconnected。模擬執行結束後設備會正常送出 Disconnected。")]
    public async Task<LiveStatusList> GetLiveStatus(
        [Description("設備代碼；不填則列出全部設備")] string? deviceCode = null,
        [Description("連線狀態篩選；不填則不限")] ConnectionState? connection = null,
        [Description("機台狀態篩選，例如 Alarm 找出告警中的設備；不填則不限")] MachineState? status = null,
        CancellationToken ct = default)
    {
        var snapshots = await api.GetSnapshotsAsync(ct);
        var items = snapshots
            .Where(s => Matches(deviceCode, s.DeviceCode))
            .Where(s => Matches(connection?.ToString(), s.Connection))
            .Where(s => Matches(status?.ToString(), s.Status))
            .OrderBy(s => s.DeviceCode, StringComparer.OrdinalIgnoreCase)
            .Select(ToLive)
            .ToList();
        if (items.Count == 0 && !string.IsNullOrWhiteSpace(deviceCode))
        {
            // Say whether the device exists, so the model does not have to guess between "unknown" and "no data yet".
            var (devices, _) = await LoadDevicesAsync(ct);
            var exists = devices.Any(d => string.Equals(d.Code, deviceCode.Trim(), StringComparison.OrdinalIgnoreCase));
            var message = exists
                ? $"設備「{deviceCode}」存在，但目前沒有符合條件的即時數據：可能還沒有執行過包含它的模擬，或狀態不符合篩選條件。"
                : $"找不到代碼為「{deviceCode}」的設備。現有設備代碼：{string.Join("、", devices.Select(d => d.Code))}";
            return new LiveStatusList(0, message, items);
        }

        var note = snapshots.Count == 0
            ? "目前沒有任何即時數據：可能還沒有執行過模擬，或模擬尚未送出遙測。"
            : items.Count == 0 ? "有即時數據，但沒有符合篩選條件的設備。" : null;
        return new LiveStatusList(items.Count, note, items);
    }

    [Description("列出最近的模擬執行（由新到舊），包含狀態、設備數、開始/結束時間與發送統計。")]
    public async Task<IReadOnlyList<RunSummary>> ListSimulationRuns(
        [Description("狀態篩選：Pending、Running、Stopping、Completed、Stopped、Failed、Interrupted；不填則不限")] SimulationRunStatus? status = null,
        [Description("最多回傳幾筆，1 到 20，預設 10")] int limit = 10,
        CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, MaxRuns);
        var runs = await api.GetRunsAsync(50, ct);
        return runs
            .Where(r => status is null || r.Status == status)
            .Take(limit)
            .Select(r => new RunSummary(r.Id, r.Status, r.DeviceCount, r.DurationSeconds, Local(r.CreatedAt), Local(r.StartedAt), Local(r.EndedAt), r.Error, r.Counters))
            .ToList();
    }

    private async Task<(IReadOnlyList<DeviceDto> Devices, Dictionary<Guid, DeviceLocation> Locations)> LoadDevicesAsync(CancellationToken ct)
    {
        var devicesTask = api.GetDevicesAsync(ct);
        var treeTask = api.GetFactoryTreeAsync(ct);
        await Task.WhenAll(devicesTask, treeTask);

        var locations = new Dictionary<Guid, DeviceLocation>();
        foreach (var f in treeTask.Result)
        foreach (var l in f.Lines)
        foreach (var s in l.Stations)
            locations[s.Id] = new DeviceLocation(f.Code, f.Name, l.Code, l.Name, s.Code, s.Name);
        return (devicesTask.Result, locations);
    }

    private LiveStatus ToLive(DeviceSnapshotDto s) =>
        new(s.DeviceCode, s.FactoryCode, s.LineCode, s.Status, s.Connection, s.RunId, s.Sequence, s.MessageCount,
            s.LastMessageKind, s.Data, Local(s.Timestamp), Local(s.ReceivedAt));

    // The API speaks UTC; the model copies timestamps verbatim, so hand it the user's local time (same zone as the system prompt).
    private DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, time.LocalTimeZone);
    private DateTimeOffset? Local(DateTimeOffset? value) => value is null ? null : Local(value.Value);

    private static bool Matches(string? filter, string? value) =>
        string.IsNullOrWhiteSpace(filter) || string.Equals(filter.Trim(), value, StringComparison.OrdinalIgnoreCase);
}

public sealed record StationInfo(string Code, string Name);
public sealed record LineInfo(string Code, string Name, IReadOnlyList<StationInfo> Stations);
public sealed record FactoryInfo(string Code, string Name, IReadOnlyList<LineInfo> Lines);

public sealed record DeviceLocation(string FactoryCode, string FactoryName, string LineCode, string LineName, string StationCode, string StationName);
public sealed record DeviceSummary(string Code, string Name, DeviceType Type, bool Enabled, DeviceLocation? Location);
public sealed record DeviceList(int Count, IReadOnlyList<DeviceSummary> Devices);

public sealed record PublishSettings(int PublishIntervalMs, string TopicTemplate, int Qos, int CycleTimeMs, int PartsPerCycle, int? TargetPartCount);

public sealed record LiveStatus(
    string DeviceCode, string FactoryCode, string LineCode, string? Status, string? Connection, string? RunId,
    long Sequence, long MessageCount, string LastMessageKind, JsonElement? Data, DateTimeOffset? Timestamp, DateTimeOffset ReceivedAt);
public sealed record LiveStatusList(int Count, string? Note, IReadOnlyList<LiveStatus> Devices);

public sealed record DeviceDetail(
    bool Found, string? Message, DeviceSummary? Device, PublishSettings? Publish,
    DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt, LiveStatus? Live);

public sealed record RunSummary(
    Guid Id, SimulationRunStatus Status, int DeviceCount, int DurationSeconds, DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, string? Error, SimulationCounters? Counters);

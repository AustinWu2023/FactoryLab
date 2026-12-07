using FactoryLab.Contracts.Api;
using FactoryLab.Modules.Monitoring.Infrastructure;
using FastEndpoints;

namespace FactoryLab.Modules.Monitoring.Features;

public sealed record MonitoringDevicesQuery
{
    /// <summary>Optional run id (N or D format) filter.</summary>
    public Guid? RunId { get; init; }
}

internal sealed class GetMonitoringDevices(MonitoringStore store) : Endpoint<MonitoringDevicesQuery, IReadOnlyList<DeviceSnapshotDto>>
{
    public override void Configure()
    {
        Get("/api/v1/monitoring/devices");
        AllowAnonymous();
        Tags("Monitoring");
        Summary(s => s.Summary = "每台設備最新狀態（snapshot）。SignalR 重連後先呼叫此 API，再只套用 sequence 較新的推播。");
    }

    public override Task HandleAsync(MonitoringDevicesQuery req, CancellationToken ct) =>
        Send.OkAsync(store.Query(req.RunId?.ToString("N")), ct);
}

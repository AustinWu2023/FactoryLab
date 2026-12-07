using System.Text.Json.Serialization;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using Microsoft.AspNetCore.SignalR.Client;

namespace FactoryLab.Web.Services;

/// <summary>
/// Per-circuit SignalR client for the API monitoring hub. After (re)connecting it reloads the HTTP snapshot and then
/// only applies pushed updates whose sequence is newer, so reconnects never regress the view.
/// </summary>
public sealed class MonitoringClient(FactoryLabApiClient api, ILogger<MonitoringClient> logger) : IAsyncDisposable
{
    private readonly Dictionary<string, DeviceSnapshotDto> _snapshots = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private HubConnection? _hub;
    private Guid? _runId;

    public event Action? Changed;
    public event Action<RunStatusNotification>? RunStatusChanged;

    public HubConnectionState State => _hub?.State ?? HubConnectionState.Disconnected;

    public IReadOnlyList<DeviceSnapshotDto> Snapshots
    {
        get { lock (_gate) return _snapshots.Values.OrderBy(s => s.DeviceKey, StringComparer.Ordinal).ToList(); }
    }

    /// <param name="runId">null = dashboard (all devices); otherwise only one run.</param>
    public async Task StartAsync(Guid? runId)
    {
        _runId = runId;
        _hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.BaseAddress, MonitoringHub.Path))
            .WithAutomaticReconnect([TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)])
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .Build();
        _hub.On<List<DeviceSnapshotDto>>(MonitoringHub.SnapshotsUpdated, Apply);
        _hub.On<RunStatusNotification>(MonitoringHub.RunStatusChanged, n => RunStatusChanged?.Invoke(n));
        _hub.Reconnected += async _ => await SubscribeAndReloadAsync();
        _hub.Reconnecting += _ => { Changed?.Invoke(); return Task.CompletedTask; };
        _hub.Closed += _ => { Changed?.Invoke(); return Task.CompletedTask; };
        try
        {
            await _hub.StartAsync();
            await SubscribeAndReloadAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning("Monitoring hub unavailable: {Message}", ex.Message);
            await ReloadAsync();
        }
    }

    public async Task ReloadAsync()
    {
        try
        {
            var snapshot = await api.GetSnapshotsAsync(_runId);
            lock (_gate)
            {
                _snapshots.Clear();
                foreach (var s in snapshot) _snapshots[s.DeviceKey] = s;
            }
        }
        catch (Exception ex) { logger.LogWarning("Snapshot reload failed: {Message}", ex.Message); }
        Changed?.Invoke();
    }

    private async Task SubscribeAndReloadAsync()
    {
        if (_hub is null) return;
        if (_runId is { } id) await _hub.InvokeAsync(MonitoringHub.SubscribeRun, id);
        else await _hub.InvokeAsync(MonitoringHub.SubscribeDashboard);
        await ReloadAsync();
    }

    private void Apply(List<DeviceSnapshotDto> updates)
    {
        lock (_gate)
        {
            foreach (var u in updates)
            {
                if (_runId is { } id && u.RunId != id.ToString("N")) continue;
                if (_snapshots.TryGetValue(u.DeviceKey, out var current) && current.RunId == u.RunId && u.Sequence < current.Sequence) continue;
                _snapshots[u.DeviceKey] = u;
            }
        }
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (_hub is not null) await _hub.DisposeAsync();
    }
}

using System.Net.Http.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using FactoryLab.SharedKernel;

namespace FactoryLab.Assistant;

/// <summary>
/// Read-only HTTP client for the FactoryLab API. The Assistant host has no database or broker access:
/// everything the model can see comes through these GET calls.
/// </summary>
public sealed class FactoryLabReadClient(HttpClient http)
{
    public async Task<IReadOnlyList<FactoryDetailDto>> GetFactoryTreeAsync(CancellationToken ct)
    {
        var factories = await GetAsync<PagedResult<FactoryDto>>("/api/v1/factories?pageSize=200", ct);
        var details = await Task.WhenAll(factories.Items.Select(f => GetAsync<FactoryDetailDto>($"/api/v1/factories/{f.Id}", ct)));
        return details;
    }

    public async Task<IReadOnlyList<DeviceDto>> GetDevicesAsync(CancellationToken ct) =>
        (await GetAsync<PagedResult<DeviceDto>>("/api/v1/devices?pageSize=200", ct)).Items;

    public Task<List<DeviceSnapshotDto>> GetSnapshotsAsync(CancellationToken ct) =>
        GetAsync<List<DeviceSnapshotDto>>("/api/v1/monitoring/devices", ct);

    public async Task<IReadOnlyList<SimulationRunDto>> GetRunsAsync(int pageSize, CancellationToken ct) =>
        (await GetAsync<PagedResult<SimulationRunDto>>($"/api/v1/simulation-runs?pageSize={pageSize}", ct)).Items;

    private async Task<T> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"FactoryLab API 回應 HTTP {(int)response.StatusCode}（GET {url}）", null, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(FactoryLabJson.Options, ct))!;
    }
}

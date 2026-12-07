using System.Net.Http.Json;
using System.Text.Json;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using FactoryLab.SharedKernel;

namespace FactoryLab.Web.Services;

/// <summary>Raised for non-success API responses; carries the ProblemDetails text for display.</summary>
public sealed class ApiException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed record WorkerStatusDto(string WorkerId, Guid? ActiveRunId, DateTimeOffset LastSeenAt);

/// <summary>Typed HTTP client for the FactoryLab API (the Web host never touches the database).</summary>
public sealed class FactoryLabApiClient(HttpClient http)
{
    private static readonly JsonSerializerOptions Json = FactoryLabJson.Options;

    public Uri BaseAddress => http.BaseAddress!;

    // Factories
    public Task<PagedResult<FactoryDto>> GetFactoriesAsync() => GetAsync<PagedResult<FactoryDto>>("/api/v1/factories?pageSize=200");
    public Task<FactoryDetailDto> GetFactoryAsync(Guid id) => GetAsync<FactoryDetailDto>($"/api/v1/factories/{id}");
    public Task<FactoryDto> CreateFactoryAsync(CreateFactoryRequest r) => SendAsync<FactoryDto>(HttpMethod.Post, "/api/v1/factories", r);
    public Task DeleteFactoryAsync(Guid id) => SendAsync<object>(HttpMethod.Delete, $"/api/v1/factories/{id}");
    public Task<ProductionLineDto> CreateLineAsync(Guid factoryId, CreateLineRequest r) => SendAsync<ProductionLineDto>(HttpMethod.Post, $"/api/v1/factories/{factoryId}/lines", r);
    public Task DeleteLineAsync(Guid id) => SendAsync<object>(HttpMethod.Delete, $"/api/v1/lines/{id}");
    public Task<StationDto> CreateStationAsync(Guid lineId, CreateStationRequest r) => SendAsync<StationDto>(HttpMethod.Post, $"/api/v1/lines/{lineId}/stations", r);
    public Task DeleteStationAsync(Guid id) => SendAsync<object>(HttpMethod.Delete, $"/api/v1/stations/{id}");

    // Templates
    public Task<PagedResult<TemplateDto>> GetTemplatesAsync() => GetAsync<PagedResult<TemplateDto>>("/api/v1/templates?pageSize=200");
    public Task<TemplateDetailDto> GetTemplateAsync(Guid id) => GetAsync<TemplateDetailDto>($"/api/v1/templates/{id}");
    public Task<TemplateDetailDto> CreateTemplateAsync(CreateTemplateRequest r) => SendAsync<TemplateDetailDto>(HttpMethod.Post, "/api/v1/templates", r);
    public Task<TemplateVersionDto> CreateTemplateVersionAsync(Guid id, CreateTemplateVersionRequest r) => SendAsync<TemplateVersionDto>(HttpMethod.Post, $"/api/v1/templates/{id}/versions", r);
    public Task DeleteTemplateAsync(Guid id) => SendAsync<object>(HttpMethod.Delete, $"/api/v1/templates/{id}");

    // Devices
    public Task<PagedResult<DeviceDto>> GetDevicesAsync() => GetAsync<PagedResult<DeviceDto>>("/api/v1/devices?pageSize=200");
    public Task<DeviceDto> CreateDeviceAsync(UpsertDeviceRequest r) => SendAsync<DeviceDto>(HttpMethod.Post, "/api/v1/devices", r);
    public Task<DeviceDto> UpdateDeviceAsync(Guid id, UpsertDeviceRequest r) => SendAsync<DeviceDto>(HttpMethod.Put, $"/api/v1/devices/{id}", r);
    public Task DeleteDeviceAsync(Guid id) => SendAsync<object>(HttpMethod.Delete, $"/api/v1/devices/{id}");

    // Scenarios
    public Task<PagedResult<ScenarioDto>> GetScenariosAsync() => GetAsync<PagedResult<ScenarioDto>>("/api/v1/scenarios?pageSize=200");
    public Task<ScenarioDto> CreateScenarioAsync(UpsertScenarioRequest r) => SendAsync<ScenarioDto>(HttpMethod.Post, "/api/v1/scenarios", r);
    public Task<ScenarioDto> UpdateScenarioAsync(Guid id, UpsertScenarioRequest r) => SendAsync<ScenarioDto>(HttpMethod.Put, $"/api/v1/scenarios/{id}", r);
    public Task DeleteScenarioAsync(Guid id) => SendAsync<object>(HttpMethod.Delete, $"/api/v1/scenarios/{id}");

    // Runs
    public Task<PagedResult<SimulationRunDto>> GetRunsAsync(int pageSize = 50) => GetAsync<PagedResult<SimulationRunDto>>($"/api/v1/simulation-runs?pageSize={pageSize}");
    public Task<SimulationRunDetailDto> GetRunAsync(Guid id) => GetAsync<SimulationRunDetailDto>($"/api/v1/simulation-runs/{id}");
    public Task<StartSimulationRunResponse> StartRunAsync(StartSimulationRunRequest r, string idempotencyKey) =>
        SendAsync<StartSimulationRunResponse>(HttpMethod.Post, "/api/v1/simulation-runs", r, idempotencyKey);
    public Task<SimulationRunDto> StopRunAsync(Guid id) => SendAsync<SimulationRunDto>(HttpMethod.Post, $"/api/v1/simulation-runs/{id}/stop");
    public Task<List<WorkerStatusDto>> GetWorkersAsync() => GetAsync<List<WorkerStatusDto>>("/api/v1/simulation/workers");

    // Monitoring
    public Task<List<DeviceSnapshotDto>> GetSnapshotsAsync(Guid? runId = null) =>
        GetAsync<List<DeviceSnapshotDto>>(runId is null ? "/api/v1/monitoring/devices" : $"/api/v1/monitoring/devices?runId={runId:N}");

    private async Task<T> GetAsync<T>(string url)
    {
        using var response = await http.GetAsync(url);
        await EnsureSuccessAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null, string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        using var response = await http.SendAsync(request);
        await EnsureSuccessAsync(response);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent || typeof(T) == typeof(object)) return default!;
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        var text = await response.Content.ReadAsStringAsync();
        var message = $"HTTP {(int)response.StatusCode}";
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.TryGetProperty("detail", out var detail)) message = detail.GetString() ?? message;
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                message += " " + string.Join(" ", errors.EnumerateObject().SelectMany(p => p.Value.EnumerateArray().Select(v => $"[{p.Name}] {v.GetString()}")));
        }
        catch (JsonException) { if (!string.IsNullOrWhiteSpace(text)) message += $": {text}"; }
        throw new ApiException((int)response.StatusCode, message);
    }
}

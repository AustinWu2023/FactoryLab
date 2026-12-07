using System.Net;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Simulation.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FactoryLab.IntegrationTests;

/// <summary>
/// E2E: create device → start → external subscriber sees telemetry → stop → query result,
/// with the real API (all background services), the real Worker host, PostgreSQL and RabbitMQ.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class EndToEndTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private ApiFactory _api = null!;
    private HttpClient _http = null!;
    private IHost _worker = null!;

    public async Task InitializeAsync()
    {
        var connectionString = await infra.CreateDatabaseAsync();
        _api = new ApiFactory(connectionString, infra.RabbitSettings("it-e2e-api"));
        _http = _api.CreateClient();

        var builder = Host.CreateApplicationBuilder();
        var settings = infra.RabbitSettings("it-e2e-worker");
        settings["Worker:WorkerId"] = "it-worker";
        settings["Worker:HeartbeatIntervalSeconds"] = "1";
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddSimulationWorker(builder.Configuration);
        _worker = builder.Build();
        await _worker.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _worker.StopAsync();
        _worker.Dispose();
        _http.Dispose();
        await _api.DisposeAsync();
    }

    private async Task<SimulationRunDto> GetRunAsync(Guid id) =>
        (await (await _http.GetAsync($"/api/v1/simulation-runs/{id}")).ReadAsync<SimulationRunDetailDto>()).Run;

    [Fact]
    public async Task Device_to_telemetry_to_stop_full_flow()
    {
        // 1. Create a device (fast interval so the test is quick).
        var create = await _http.PostJsonAsync("/api/v1/devices", new UpsertDeviceRequest
        {
            StationId = DemoIds.Station1, TemplateVersionId = DemoIds.CncTemplateV1, Code = "E2E-001", Name = "E2E CNC",
            Type = DeviceType.Cnc, PublishIntervalMs = 200, CycleTimeMs = 1000, Qos = 1,
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var device = await create.ReadAsync<DeviceDto>();

        await using var subscriber = await TestSubscriber.ConnectAsync(infra, "factory/F1/L1/E2E-001/#");

        // 2. Start (202) — idempotent on the same key.
        var start = await _http.PostJsonAsync("/api/v1/simulation-runs", new StartSimulationRunRequest { DeviceIds = [device.Id], DurationSeconds = 120, Seed = 7 }, "e2e");
        Assert.Equal(HttpStatusCode.Accepted, start.StatusCode);
        var runId = (await start.ReadAsync<StartSimulationRunResponse>()).RunId;
        await Wait.UntilAsync(async () => (await GetRunAsync(runId)).Status == SimulationRunStatus.Running, TimeSpan.FromSeconds(30), "run Running");
        var again = await _http.PostJsonAsync("/api/v1/simulation-runs", new StartSimulationRunRequest { DeviceIds = [device.Id], DurationSeconds = 120, Seed = 7 }, "e2e");
        Assert.Equal(runId, (await again.ReadAsync<StartSimulationRunResponse>()).RunId);

        // 3. The external subscriber receives telemetry with the documented topic and payload.
        await Wait.UntilAsync(() => subscriber.Messages.Count(m => m.Topic.EndsWith("/telemetry")) >= 5, TimeSpan.FromSeconds(30), "telemetry received");
        var telemetry = subscriber.Messages.First(m => m.Topic.EndsWith("/telemetry"));
        Assert.Equal("factory/F1/L1/E2E-001/telemetry", telemetry.Topic);
        var json = HttpJson.Json(telemetry.Payload);
        Assert.Equal(1, json.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(runId.ToString("N"), json.GetProperty("runId").GetString());
        Assert.Equal("E2E-001", json.GetProperty("deviceId").GetString());
        Assert.True(json.GetProperty("data").TryGetProperty("spindleSpeed", out _));
        Assert.StartsWith($"{runId:N}:E2E-001:", json.GetProperty("messageId").GetString());

        // 4. Monitoring snapshot (AMQP monitoring queue → store → HTTP).
        await Wait.UntilAsync(async () =>
        {
            var snapshots = await (await _http.GetAsync($"/api/v1/monitoring/devices?runId={runId:N}")).ReadAsync<List<DeviceSnapshotDto>>();
            return snapshots.Any(s => s.DeviceCode == "E2E-001" && s.Sequence > 0);
        }, TimeSpan.FromSeconds(20), "monitoring snapshot");

        // 5. Stop (202) and the run settles as Stopped.
        var stop = await _http.PostAsync($"/api/v1/simulation-runs/{runId}/stop", null);
        Assert.Equal(HttpStatusCode.Accepted, stop.StatusCode);
        await Wait.UntilAsync(async () => (await GetRunAsync(runId)).Status == SimulationRunStatus.Stopped, TimeSpan.FromSeconds(30), "run Stopped");

        // 6. After stopping nothing more is published (in-flight messages are allowed a short grace period).
        await Task.Delay(1500);
        var countAfterStop = subscriber.Messages.Count(m => m.Topic.EndsWith("/telemetry"));
        await Task.Delay(3000);
        Assert.Equal(countAfterStop, subscriber.Messages.Count(m => m.Topic.EndsWith("/telemetry")));

        // 7. Result is queryable and a new run can start again.
        var run = await GetRunAsync(runId);
        Assert.True(run.Counters!.Published > 0);
        Assert.NotNull(run.EndedAt);
        var next = await _http.PostJsonAsync("/api/v1/simulation-runs", new StartSimulationRunRequest { DeviceIds = [device.Id], DurationSeconds = 2 });
        Assert.Equal(HttpStatusCode.Accepted, next.StatusCode);
        var nextId = (await next.ReadAsync<StartSimulationRunResponse>()).RunId;
        await Wait.UntilAsync(async () => (await GetRunAsync(nextId)).Status == SimulationRunStatus.Completed, TimeSpan.FromSeconds(30), "short run Completed");
    }
}

using System.Net;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Messaging;
using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using FactoryLab.Infrastructure.Messaging.Amqp;
using FactoryLab.Modules.Simulation;
using FactoryLab.Modules.Simulation.Domain;
using FactoryLab.Modules.Simulation.Infrastructure;
using FactoryLab.Modules.Simulation.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using RabbitMQ.Client;

namespace FactoryLab.IntegrationTests;

/// <summary>API control plane against real PostgreSQL/RabbitMQ with background services driven manually by the test.</summary>
[Collection(InfrastructureCollection.Name)]
public sealed class ControlPlaneTests(InfrastructureFixture infra) : IAsyncLifetime
{
    private ApiFactory _api = null!;
    private HttpClient _http = null!;
    private string _connectionString = "";

    public async Task InitializeAsync()
    {
        _connectionString = await infra.CreateDatabaseAsync();
        var settings = infra.RabbitSettings("it-control-plane");
        settings["Simulation:BackgroundServices"] = "false";
        _api = new ApiFactory(_connectionString, settings);
        _http = _api.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _api.DisposeAsync();
    }

    private async Task<Guid> StartRunAsync(string? key = null, StartSimulationRunRequest? body = null)
    {
        var response = await _http.PostJsonAsync("/api/v1/simulation-runs", body ?? new StartSimulationRunRequest { DurationSeconds = 30 }, key);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.ReadAsync<StartSimulationRunResponse>()).RunId;
    }

    private async Task StopAllActiveAsync()
    {
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SimulationDbContext>();
        foreach (var run in await db.Runs.Where(r => r.ActiveSlot != null).ToListAsync())
            run.Finish(SimulationRunStatus.Stopped, DateTimeOffset.UtcNow, null, "test cleanup");
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Migrations_create_one_schema_per_module_and_initialization_is_serialized()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT table_schema || '.' || table_name FROM information_schema.tables
            WHERE table_schema IN ('factory','device','template','scenario','simulation','monitoring') ORDER BY 1
            """, connection);
        var tables = new List<string>();
        await using (var reader = await cmd.ExecuteReaderAsync()) while (await reader.ReadAsync()) tables.Add(reader.GetString(0));

        foreach (var expected in new[] { "factory.factories", "factory.production_lines", "factory.stations", "device.devices", "device.device_configs",
                     "template.templates", "template.template_versions", "scenario.scenarios", "scenario.scenario_steps",
                     "simulation.simulation_runs", "simulation.outbox_messages", "simulation.inbox_messages", "monitoring.device_snapshots" })
            Assert.Contains(expected, tables);
        foreach (var schema in new[] { "factory", "device", "template", "scenario", "simulation", "monitoring" })
            Assert.Contains($"{schema}.__ef_migrations_history", tables);

        // Two concurrent initializations (e.g. two API instances) must not conflict thanks to the advisory lock.
        var init = typeof(Program).Assembly.GetType("FactoryLab.Api.Infrastructure.DatabaseInitializer")!.GetMethod("InitializeAsync")!;
        Task Run() => (Task)init.Invoke(null, [_api.Services, _connectionString, true, NullLogger.Instance, CancellationToken.None])!;
        await Task.WhenAll(Run(), Run());

        var devices = await (await _http.GetAsync("/api/v1/devices")).ReadAsync<FactoryLab.SharedKernel.PagedResult<DeviceDto>>();
        Assert.Equal(3, devices.TotalCount); // seed is idempotent
    }

    [Fact]
    public async Task Start_writes_run_and_outbox_atomically_and_is_idempotent()
    {
        await StopAllActiveAsync();
        var runId = await StartRunAsync("key-1");

        Assert.Equal(runId, await StartRunAsync("key-1")); // same key + same body → same run
        var differentBody = await _http.PostJsonAsync("/api/v1/simulation-runs", new StartSimulationRunRequest { DurationSeconds = 31 }, "key-1");
        Assert.Equal(HttpStatusCode.Conflict, differentBody.StatusCode);
        var second = await _http.PostJsonAsync("/api/v1/simulation-runs", new StartSimulationRunRequest { DurationSeconds = 30 });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode); // max one active run

        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SimulationDbContext>();
        var run = await db.Runs.SingleAsync(r => r.Id == runId);
        Assert.Equal(SimulationRunStatus.Pending, run.Status); // the API never marks Running by itself
        Assert.Equal(3, run.DeviceCount);
        var outbox = await db.OutboxMessages.Where(o => o.RunId == runId).ToListAsync();
        Assert.Single(outbox);
        Assert.Equal(MessageTypes.StartSimulation, outbox[0].Type);
        Assert.Null(outbox[0].DispatchedAt);
        await StopAllActiveAsync();
    }

    private sealed class FailingPublisher : IAmqpPublisher
    {
        public Task PublishAsync(string exchange, string routingKey, MessageEnvelope envelope, CancellationToken ct) =>
            throw new InvalidOperationException("broker unavailable");
    }

    [Fact]
    public async Task Outbox_retries_with_backoff_and_marks_dispatched_only_after_broker_confirm()
    {
        await StopAllActiveAsync();
        var runId = await StartRunAsync();
        var sp = _api.Services;

        var failing = ActivatorUtilities.CreateInstance<OutboxDispatcher>(sp, new FailingPublisher());
        Assert.Equal(0, await failing.DispatchBatchAsync(CancellationToken.None));
        using (var scope = sp.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<SimulationDbContext>().OutboxMessages.SingleAsync(o => o.RunId == runId);
            Assert.Equal(1, row.Attempts);
            Assert.Null(row.DispatchedAt);
            Assert.Contains("broker unavailable", row.LastError);
            Assert.True(row.NextAttemptAt > DateTimeOffset.UtcNow);
        }

        // Make the row due again and dispatch through the real broker (publisher confirms).
        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            await new NpgsqlCommand("UPDATE simulation.outbox_messages SET next_attempt_at = now() - interval '1 second'", conn).ExecuteNonQueryAsync();
        }
        var amqp = sp.GetRequiredService<RabbitMqConnection>();
        await using var channel = await amqp.CreateChannelAsync(false, CancellationToken.None);
        await AmqpTopologyInitializer.DeclareAsync(channel, CancellationToken.None);
        await channel.QueuePurgeAsync(AmqpTopology.WorkerCommandsQueue);

        var real = ActivatorUtilities.CreateInstance<OutboxDispatcher>(sp);
        Assert.Equal(1, await real.DispatchBatchAsync(CancellationToken.None));
        using (var scope = sp.CreateScope())
        {
            var row = await scope.ServiceProvider.GetRequiredService<SimulationDbContext>().OutboxMessages.SingleAsync(o => o.RunId == runId);
            Assert.NotNull(row.DispatchedAt);
            Assert.Equal(2, row.Attempts);
        }
        var delivered = await channel.BasicGetAsync(AmqpTopology.WorkerCommandsQueue, autoAck: true);
        Assert.NotNull(delivered);
        Assert.Equal(AmqpTopology.StartRoutingKey, delivered!.RoutingKey);
        await StopAllActiveAsync();
    }

    private SimulationEventProcessor Processor(IServiceScope scope, TimeProvider? time = null) => new(
        scope.ServiceProvider.GetRequiredService<SimulationDbContext>(), scope.ServiceProvider.GetRequiredService<IRunStatusNotifier>(),
        scope.ServiceProvider.GetRequiredService<WorkerStatusTracker>(), time ?? TimeProvider.System, NullLogger.Instance);

    [Fact]
    public async Task Inbox_deduplicates_events_and_terminal_state_ignores_late_progress()
    {
        await StopAllActiveAsync();
        var runId = await StartRunAsync();
        var started = MessageEnvelope.Create(MessageTypes.SimulationStarted, runId, new SimulationStarted(runId, "w", DateTimeOffset.UtcNow, 3), DateTimeOffset.UtcNow, messageId: $"{runId:N}:started");
        var completed = MessageEnvelope.Create(MessageTypes.SimulationCompleted, runId, new SimulationCompleted(runId, DateTimeOffset.UtcNow, new(100, 0, 0, 0, 0)), DateTimeOffset.UtcNow);
        var lateProgress = MessageEnvelope.Create(MessageTypes.SimulationProgress, runId, new SimulationProgress(runId, 99, new(999, 0, 0, 0, 0)), DateTimeOffset.UtcNow);

        foreach (var envelope in new[] { started, started, completed, lateProgress, completed })
        {
            using var scope = _api.Services.CreateScope();
            Assert.Equal(ConsumeResult.Ack, await Processor(scope).ProcessAsync(envelope, CancellationToken.None));
        }

        using var verify = _api.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<SimulationDbContext>();
        var run = await db.Runs.SingleAsync(r => r.Id == runId);
        Assert.Equal(SimulationRunStatus.Completed, run.Status);
        Assert.Equal(100, run.Published);
        Assert.Null(run.ActiveSlot);
        Assert.Equal(3, await db.InboxMessages.CountAsync(m => m.MessageId.StartsWith(runId.ToString("N")) || m.MessageId == completed.MessageId || m.MessageId == lateProgress.MessageId));
    }

    [Fact]
    public async Task Missing_worker_heartbeat_interrupts_the_run()
    {
        await StopAllActiveAsync();
        var runId = await StartRunAsync();
        using (var scope = _api.Services.CreateScope())
        {
            var started = MessageEnvelope.Create(MessageTypes.SimulationStarted, runId, new SimulationStarted(runId, "w", DateTimeOffset.UtcNow, 3), DateTimeOffset.UtcNow);
            await Processor(scope).ProcessAsync(started, CancellationToken.None);
        }

        var options = _api.Services.GetRequiredService<IOptions<SimulationOptions>>();
        var future = new FakeTimeProvider(DateTimeOffset.UtcNow.AddSeconds(options.Value.HeartbeatTimeoutSeconds + 5));
        var supervisor = ActivatorUtilities.CreateInstance<RunSupervisor>(_api.Services, (TimeProvider)future);
        Assert.Equal(1, await supervisor.CheckAsync(CancellationToken.None));

        var detail = await (await _http.GetAsync($"/api/v1/simulation-runs/{runId}")).ReadAsync<SimulationRunDetailDto>();
        Assert.Equal(SimulationRunStatus.Interrupted, detail.Run.Status);
        Assert.Contains("heartbeat", detail.Run.Error);
    }

    [Fact]
    public async Task Rest_api_returns_problem_details_for_validation_not_found_and_conflict()
    {
        var qos2 = await _http.PostJsonAsync("/api/v1/devices", new UpsertDeviceRequest
        {
            StationId = DemoIds.Station1, TemplateVersionId = DemoIds.CncTemplateV1, Code = "X-1", Name = "x", Type = DeviceType.Cnc, Qos = 2,
        });
        Assert.Equal(HttpStatusCode.BadRequest, qos2.StatusCode);
        Assert.Equal("application/problem+json", qos2.Content.Headers.ContentType?.MediaType);
        Assert.Contains("QoS 2", await qos2.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync($"/api/v1/devices/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _http.DeleteAsync($"/api/v1/templates/{DemoIds.CncTemplate}")).StatusCode);
        var dup = await _http.PostJsonAsync("/api/v1/factories", new CreateFactoryRequest { Code = "F1", Name = "dup" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
    }
}

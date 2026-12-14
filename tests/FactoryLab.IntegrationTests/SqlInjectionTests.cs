using System.Diagnostics;
using System.Net;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Contracts.Simulation;
using Npgsql;

namespace FactoryLab.IntegrationTests;

/// <summary>
/// SQL injection attempts through the REST API against real PostgreSQL. The architecture tests forbid raw SQL APIs
/// (RawSqlTests); these show the result at runtime: hostile text is stored and returned as plain data, typed
/// parameters reject it before any query runs, and the database is untouched afterwards.
/// </summary>
[Collection(InfrastructureCollection.Name)]
public sealed class SqlInjectionTests(InfrastructureFixture infra) : IAsyncLifetime
{
    /// <summary>Classic payloads: statement stacking, tautologies, comments, dollar quoting, time-based probes.</summary>
    public static readonly TheoryData<string> Payloads =
    [
        "'; DROP TABLE device.devices; --",
        "x'); DELETE FROM factory.factories; --",
        "' OR '1'='1",
        "' OR 1=1 --",
        "\" OR \"\"=\"",
        "1; TRUNCATE simulation.simulation_runs CASCADE",
        "$$; DROP SCHEMA device CASCADE; $$",
        "' UNION SELECT usename, passwd FROM pg_shadow --",
        "'; SELECT pg_sleep(5); --",
        "\\'; DROP TABLE device.devices; --",
        "ʼ OR 1=1 --", // U+02BC, a look-alike quote
        "Robert'); DROP TABLE factory.factories;/*",
    ];

    private ApiFactory _api = null!;
    private HttpClient _http = null!;
    private string _connectionString = "";

    public async Task InitializeAsync()
    {
        _connectionString = await infra.CreateDatabaseAsync();
        var settings = infra.RabbitSettings("it-sql-injection");
        settings["Simulation:BackgroundServices"] = "false";
        _api = new ApiFactory(_connectionString, settings);
        _http = _api.CreateClient();
        // The first request runs the migrations and seeds the demo data.
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/api/v1/factories")).StatusCode);
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _api.DisposeAsync();
    }

    [Theory]
    [MemberData(nameof(Payloads))]
    public async Task Payload_in_a_free_text_field_is_stored_and_returned_verbatim(string payload)
    {
        var before = await DatabaseShapeAsync();
        var stopwatch = Stopwatch.StartNew();

        var created = await _http.PostJsonAsync("/api/v1/factories", new CreateFactoryRequest { Code = NewCode(), Name = payload });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var factory = await created.ReadAsync<FactoryDto>();

        var device = await _http.PostJsonAsync("/api/v1/devices", new UpsertDeviceRequest
        {
            StationId = DemoIds.Station1, TemplateVersionId = DemoIds.CncTemplateV1, Code = NewCode(), Name = payload,
            Type = DeviceType.Cnc, Enabled = false,
        });
        Assert.Equal(HttpStatusCode.Created, device.StatusCode);
        var deviceId = (await device.ReadAsync<DeviceDto>()).Id;

        // Read back through the API and straight from the table: the exact text, nothing executed.
        Assert.Equal(payload, (await (await _http.GetAsync($"/api/v1/factories/{factory.Id}")).ReadAsync<FactoryDetailDto>()).Name);
        Assert.Equal(payload, (await (await _http.GetAsync($"/api/v1/devices/{deviceId}")).ReadAsync<DeviceDto>()).Name);
        Assert.Equal(payload, await ScalarAsync<string>("SELECT name FROM device.devices WHERE id = @id", ("id", (object)deviceId)));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4), $"Took {stopwatch.Elapsed}: a time-based payload may have run.");

        // No table, row or schema went missing beyond what this test added.
        var after = await DatabaseShapeAsync();
        Assert.Equal(before.Tables, after.Tables);
        Assert.Equal(before.Factories + 1, after.Factories);
        Assert.Equal(before.Devices + 1, after.Devices);
    }

    [Theory]
    [MemberData(nameof(Payloads))]
    public async Task Payload_in_a_code_field_is_rejected_by_validation(string payload)
    {
        var before = await DatabaseShapeAsync();

        var response = await _http.PostJsonAsync("/api/v1/factories", new CreateFactoryRequest { Code = payload, Name = "x" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("code", await response.Content.ReadAsStringAsync());
        Assert.Equal(before, await DatabaseShapeAsync());
    }

    [Theory]
    [InlineData("/api/v1/devices?factoryId=' OR '1'='1")]
    [InlineData("/api/v1/devices?stationId=00000000-0000-0000-0000-000000000000' OR 1=1 --")]
    [InlineData("/api/v1/devices?pageSize=10; DROP TABLE device.devices")]
    [InlineData("/api/v1/simulation-runs?page=1 OR 1=1")]
    [InlineData("/api/v1/monitoring/devices?runId=' OR 1=1 --")]
    public async Task Payload_in_a_typed_query_parameter_is_rejected_before_any_query(string url)
    {
        var before = await DatabaseShapeAsync();

        var response = await _http.GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await DatabaseShapeAsync());
    }

    [Theory]
    [InlineData("/api/v1/devices/' OR '1'='1")]
    [InlineData("/api/v1/factories/1; DROP TABLE factory.factories")]
    [InlineData("/api/v1/simulation-runs/x' UNION SELECT 1 --")]
    public async Task Payload_in_a_route_id_matches_no_endpoint(string url)
    {
        var response = await _http.GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string NewCode() => $"SQLI-{Guid.NewGuid():N}"[..20];

    private sealed record Shape(long Tables, long Factories, long Devices);

    private async Task<Shape> DatabaseShapeAsync() => new(
        await ScalarAsync<long>("""
            SELECT count(*) FROM information_schema.tables
            WHERE table_schema NOT IN ('pg_catalog', 'information_schema')
            """),
        await ScalarAsync<long>("SELECT count(*) FROM factory.factories"),
        await ScalarAsync<long>("SELECT count(*) FROM device.devices"));

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}

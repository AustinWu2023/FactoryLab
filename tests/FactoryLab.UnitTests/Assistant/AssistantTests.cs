using System.Net;
using System.Text;
using System.Text.Json;
using FactoryLab.Assistant;
using FactoryLab.Assistant.Tools;
using FactoryLab.Contracts;
using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Simulation;
using FactoryLab.SharedKernel;
using FactoryLab.Web.Services;
using Microsoft.Extensions.Time.Testing;

namespace FactoryLab.UnitTests.Assistant;

public class DeviceToolsTests
{
    private static readonly Guid FactoryId = Guid.NewGuid(), LineId = Guid.NewGuid(), Station1 = Guid.NewGuid(), Station2 = Guid.NewGuid();
    private static readonly DateTimeOffset UtcNoon = new(2026, 12, 8, 4, 0, 0, TimeSpan.Zero);

    private static DeviceDto Device(string code, DeviceType type, Guid station, bool enabled = true) =>
        new(Guid.NewGuid(), station, FactoryId, Guid.NewGuid(), code, $"{code} name", type, enabled,
            1000, "factorylab/{factory}/{line}/{device}", 1, 10_000, 1, null, UtcNoon, UtcNoon);

    private static DeviceTools CreateTools(List<DeviceSnapshotDto>? snapshots = null)
    {
        var routes = new Dictionary<string, object>
        {
            ["/api/v1/factories?pageSize=200"] = new PagedResult<FactoryDto>([new FactoryDto(FactoryId, "F1", "Demo Factory", UtcNoon)], 1, 200, 1),
            [$"/api/v1/factories/{FactoryId}"] = new FactoryDetailDto(FactoryId, "F1", "Demo Factory", UtcNoon,
            [
                new ProductionLineDetailDto(LineId, FactoryId, "L1", "Line 1",
                [
                    new StationDto(Station1, LineId, "S1", "Cell 1"),
                    new StationDto(Station2, LineId, "S2", "Cell 2"),
                ]),
            ]),
            ["/api/v1/devices?pageSize=200"] = new PagedResult<DeviceDto>(
            [
                Device("PLC-001", DeviceType.Plc, Station2),
                Device("CNC-001", DeviceType.Cnc, Station1),
                Device("CNC-002", DeviceType.Cnc, Station1, enabled: false),
            ], 1, 200, 3),
            ["/api/v1/monitoring/devices"] = snapshots ?? [],
        };
        var http = new HttpClient(new StubHandler(routes)) { BaseAddress = new Uri("http://api") };

        var time = new FakeTimeProvider(UtcNoon);
        time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8"));
        return new DeviceTools(new FactoryLabReadClient(http), time);
    }

    private static DeviceSnapshotDto Snapshot(string code, string connection) =>
        new($"F1/L1/{code}", "F1", "L1", code, "run-1", 42, "Running", connection, "telemetry",
            JsonSerializer.SerializeToElement(new { temperature = 41.5 }), UtcNoon, UtcNoon, 100);

    [Fact]
    public async Task ListDevices_filters_by_type_and_resolves_location()
    {
        var result = await CreateTools().ListDevices(type: DeviceType.Cnc);

        Assert.Equal(2, result.Count);
        Assert.Equal(["CNC-001", "CNC-002"], result.Devices.Select(d => d.Code));
        Assert.All(result.Devices, d => Assert.Equal(("F1", "L1", "S1"), (d.Location!.FactoryCode, d.Location.LineCode, d.Location.StationCode)));
    }

    [Fact]
    public async Task ListDevices_enabledOnly_and_line_filter()
    {
        var tools = CreateTools();

        var enabled = await tools.ListDevices(enabledOnly: true);
        Assert.Equal(["CNC-001", "PLC-001"], enabled.Devices.Select(d => d.Code));

        var otherLine = await tools.ListDevices(lineCode: "L9");
        Assert.Equal(0, otherLine.Count);
    }

    [Fact]
    public async Task GetDevice_is_case_insensitive_and_includes_live_data_in_local_time()
    {
        var detail = await CreateTools([Snapshot("CNC-001", "Connected")]).GetDevice("cnc-001");

        Assert.True(detail.Found);
        Assert.Equal("CNC-001", detail.Device!.Code);
        Assert.NotNull(detail.Live);
        Assert.Equal(TimeSpan.FromHours(8), detail.Live!.ReceivedAt.Offset);
        Assert.Equal(UtcNoon, detail.Live.ReceivedAt);
    }

    [Fact]
    public async Task GetDevice_unknown_code_lists_known_codes()
    {
        var detail = await CreateTools().GetDevice("XYZ-9");

        Assert.False(detail.Found);
        Assert.Contains("CNC-001", detail.Message);
    }

    [Fact]
    public async Task GetLiveStatus_filters_by_connection_and_explains_empty_results()
    {
        var tools = CreateTools([Snapshot("CNC-001", "Connected"), Snapshot("PLC-001", "Disconnected")]);

        var offline = await tools.GetLiveStatus(connection: ConnectionState.Disconnected);
        Assert.Equal(["PLC-001"], offline.Devices.Select(d => d.DeviceCode));

        var running = await tools.GetLiveStatus(status: MachineState.Running);
        Assert.Equal(2, running.Count);

        var none = await CreateTools().GetLiveStatus();
        Assert.Equal(0, none.Count);
        Assert.NotNull(none.Note);
    }

    [Fact]
    public void Tool_schemas_expose_enums_as_strings()
    {
        var tools = AssistantChatService.CreateTools(CreateTools());

        Assert.Equal(["list_factories", "list_devices", "get_device", "get_live_status", "list_simulation_runs"], tools.Select(t => t.Name));
        var listDevices = (Microsoft.Extensions.AI.AIFunction)tools[1];
        Assert.Contains("\"Cnc\"", listDevices.JsonSchema.GetRawText());
    }

    private sealed class StubHandler(Dictionary<string, object> routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method); // the assistant must never write
            var path = request.RequestUri!.PathAndQuery;
            var response = routes.TryGetValue(path, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(body, body.GetType(), FactoryLabJson.Options), Encoding.UTF8, "application/json"),
                }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
            return Task.FromResult(response);
        }
    }
}

public class AssistantRequestValidationTests
{
    private static readonly AssistantOptions Options = new() { MaxMessageLength = 10 };

    private static AssistantChatRequest Request(params (string Role, string Content)[] messages) =>
        new() { Messages = messages.Select(m => new AssistantChatMessage(m.Role, m.Content)).ToList() };

    [Fact]
    public void Accepts_alternating_conversation_ending_with_user() =>
        Assert.Null(AssistantChatService.Validate(Request(("user", "hi"), ("assistant", "hello"), ("user", "devices?")), Options));

    [Theory]
    [InlineData("system", "hi")]
    [InlineData("user", " ")]
    [InlineData("user", "this is far too long")]
    public void Rejects_bad_messages(string role, string content) =>
        Assert.NotNull(AssistantChatService.Validate(Request((role, content)), Options));

    [Fact]
    public void Rejects_empty_or_assistant_last()
    {
        Assert.NotNull(AssistantChatService.Validate(Request(), Options));
        Assert.NotNull(AssistantChatService.Validate(Request(("user", "hi"), ("assistant", "hello")), Options));
    }
}

public class ChatMarkdownTests
{
    [Theory]
    [InlineData("https://example.com", true)]
    [InlineData("http://localhost:5081/devices", true)]
    [InlineData("devices", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,<b>x</b>", false)]
    [InlineData("//evil.example", false)]
    public void Only_http_and_relative_links_are_kept(string url, bool safe) =>
        Assert.Equal(safe, ChatMarkdown.IsSafe(url));

    [Fact]
    public void Raw_html_is_escaped_and_tables_render()
    {
        var html = ChatMarkdown.ToHtml("<script>alert(1)</script>\n\n| a | b |\n|---|---|\n| 1 | 2 |").Value;

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("<table>", html);
    }
}

using System.Text.Json.Serialization;
using FactoryLab.Api.Infrastructure;
using FactoryLab.Infrastructure.Messaging;
using FactoryLab.Modules.Device;
using FactoryLab.Modules.Factory;
using FactoryLab.Modules.Monitoring;
using FactoryLab.Modules.Scenario;
using FactoryLab.Modules.Simulation;
using FactoryLab.Modules.Template;
using FastEndpoints;
using FastEndpoints.Swagger;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;
var connectionString = configuration.GetConnectionString("FactoryLab")
    ?? throw new InvalidOperationException("ConnectionStrings:FactoryLab is not configured.");
var monitoringViaAmqp = configuration.GetValue("Mqtt:BrokerSupportsAmqpBridge", true);

// Composition root: modules are registered in-process; they talk through FactoryLab.Contracts interfaces only.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddFactoryLabAmqp(configuration);
builder.Services
    .AddFactoryModule(connectionString)
    .AddTemplateModule(connectionString)
    .AddDeviceModule(connectionString)
    .AddScenarioModule(connectionString)
    .AddSimulationModule(connectionString, configuration, configuration.GetValue("Simulation:BackgroundServices", true))
    .AddMonitoringModule(connectionString, monitoringViaAmqp);

builder.Services.AddFastEndpoints(o => o.Assemblies =
[
    typeof(FactoryModule).Assembly, typeof(TemplateModule).Assembly, typeof(DeviceModule).Assembly,
    typeof(ScenarioModule).Assembly, typeof(SimulationModule).Assembly, typeof(MonitoringModule).Assembly,
]);
builder.Services.SwaggerDocument(o =>
{
    o.ShortSchemaNames = true;
    o.DocumentSettings = s =>
    {
        s.Title = "FactoryLab API";
        s.Version = "v1";
        s.Description = "Virtual Factory Simulation & Testing Platform — control plane.";
    };
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.AddHealthChecks()
    .AddNpgSql(connectionString, name: "postgresql", tags: ["ready"])
    .AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);

var app = builder.Build();

if (configuration.GetValue("Database:MigrateOnStartup", true))
{
    await DatabaseInitializer.InitializeAsync(app.Services, connectionString, configuration.GetValue("Database:SeedDemoData", true),
        app.Logger, app.Lifetime.ApplicationStopping);
}
if (args.Contains("--migrate-only")) return;

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseFastEndpoints(c =>
{
    // Same shape as ProblemDetailsExceptionHandler: RFC 7807 ValidationProblemDetails with an errors dictionary.
    c.Errors.ContentType = "application/problem+json";
    c.Errors.ResponseBuilder = (failures, ctx, status) => new Microsoft.AspNetCore.Mvc.ValidationProblemDetails(
        failures.GroupBy(f => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(f.PropertyName))
                .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).ToArray()))
    {
        Status = status,
        Title = "Bad Request",
        Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        Detail = "請求內容驗證失敗。",
        Instance = ctx.Request.Path,
    };
    c.Serializer.Options.Converters.Add(new JsonStringEnumConverter());
    c.Serializer.Options.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
app.UseSwaggerGen();
app.MapMonitoringHub();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();

/// <summary>Entry point marker for WebApplicationFactory in integration tests.</summary>
public partial class Program;

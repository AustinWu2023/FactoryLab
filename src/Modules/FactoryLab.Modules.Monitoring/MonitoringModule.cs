using FactoryLab.Contracts.Api;
using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Monitoring.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace FactoryLab.Modules.Monitoring;

public static class MonitoringModule
{
    /// <param name="consumeBrokerTraffic">false when the MQTT broker has no AMQP bridge (external broker): monitoring is then unavailable.</param>
    public static IServiceCollection AddMonitoringModule(this IServiceCollection services, string connectionString, bool consumeBrokerTraffic = true)
    {
        services.AddDbContext<MonitoringDbContext>(o => MonitoringDbContext.Configure(o, connectionString));
        services.AddScoped<IModuleDatabase, MonitoringModuleDatabase>();
        services.AddSingleton<MonitoringStore>();
        services.AddSingleton<IRunStatusNotifier, SignalRRunStatusNotifier>();
        services.AddSignalR().AddJsonProtocol(o =>
            o.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
        if (consumeBrokerTraffic) services.AddHostedService<MonitoringConsumer>();
        services.AddHostedService<MonitoringFlusher>();
        return services;
    }

    public static IEndpointRouteBuilder MapMonitoringHub(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHub<MonitoringHubEndpoint>(MonitoringHub.Path);
        return endpoints;
    }
}

using FactoryLab.Infrastructure.Messaging;
using FactoryLab.Infrastructure.Messaging.Mqtt;

namespace FactoryLab.Simulation.Worker;

public static class WorkerHost
{
    /// <summary>Registers Worker services; shared by Program and in-process integration tests.</summary>
    public static IServiceCollection AddSimulationWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddOptions<WorkerOptions>().Bind(configuration.GetSection(WorkerOptions.Section));
        services.AddFactoryLabAmqp(configuration);
        services.AddFactoryLabMqtt(configuration);
        services.AddSingleton<SimulationRunManager>();
        services.AddHostedService(sp => sp.GetRequiredService<SimulationRunManager>());
        services.AddHostedService<CommandConsumer>();
        services.AddHostedService<HeartbeatService>();
        return services;
    }
}

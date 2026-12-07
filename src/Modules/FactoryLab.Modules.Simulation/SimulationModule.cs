using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Simulation.Features;
using FactoryLab.Modules.Simulation.Infrastructure;
using FactoryLab.Modules.Simulation.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FactoryLab.Modules.Simulation;

public static class SimulationModule
{
    /// <param name="enableBackgroundServices">false in tests that drive the dispatcher/consumer manually.</param>
    public static IServiceCollection AddSimulationModule(this IServiceCollection services, string connectionString,
        IConfiguration configuration, bool enableBackgroundServices = true)
    {
        services.AddOptions<SimulationOptions>().Bind(configuration.GetSection(SimulationOptions.Section));
        services.AddDbContext<SimulationDbContext>(o => SimulationDbContext.Configure(o, connectionString));
        services.AddScoped<ISimulationRunQueries, SimulationRunQueries>();
        services.AddScoped<IModuleDatabase, SimulationModuleDatabase>();
        services.AddScoped<SnapshotBuilder>();
        services.AddSingleton<OutboxSignal>();
        services.AddSingleton<WorkerStatusTracker>();
        services.TryAddSingleton<IRunStatusNotifier, NullRunStatusNotifier>();
        if (enableBackgroundServices)
        {
            services.AddHostedService<OutboxDispatcher>();
            services.AddHostedService<SimulationEventConsumer>();
            services.AddHostedService<RunSupervisor>();
        }
        return services;
    }
}

internal sealed class SimulationRunQueries(SimulationDbContext db) : ISimulationRunQueries
{
    public Task<bool> IsDeviceInActiveRunAsync(Guid deviceId, CancellationToken ct) =>
        db.Runs.AnyAsync(r => r.ActiveSlot != null && r.DeviceIds.Contains(deviceId), ct);
}

internal sealed class SimulationModuleDatabase(SimulationDbContext db) : IModuleDatabase
{
    public string ModuleName => "simulation";
    public int Order => 50;
    public Task MigrateAsync(CancellationToken ct) => db.Database.MigrateAsync(ct);
    public Task SeedDemoDataAsync(CancellationToken ct) => Task.CompletedTask;
}

internal sealed class NullRunStatusNotifier : IRunStatusNotifier
{
    public Task RunStatusChangedAsync(RunStatusNotification notification, CancellationToken ct) => Task.CompletedTask;
}

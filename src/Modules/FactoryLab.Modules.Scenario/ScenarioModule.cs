using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Scenario.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FactoryLab.Modules.Scenario;

public static class ScenarioModule
{
    public static IServiceCollection AddScenarioModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<ScenarioDbContext>(o => ScenarioDbContext.Configure(o, connectionString));
        services.AddScoped<IScenarioQueries, ScenarioQueries>();
        services.AddScoped<IModuleDatabase, ScenarioModuleDatabase>();
        return services;
    }
}

using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Factory.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FactoryLab.Modules.Factory;

public static class FactoryModule
{
    public static IServiceCollection AddFactoryModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<FactoryDbContext>(o => FactoryDbContext.Configure(o, connectionString));
        services.AddScoped<IFactoryHierarchyQueries, FactoryHierarchyQueries>();
        services.AddScoped<IModuleDatabase, FactoryModuleDatabase>();
        return services;
    }
}

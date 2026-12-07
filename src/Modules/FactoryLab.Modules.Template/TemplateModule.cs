using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Template.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FactoryLab.Modules.Template;

public static class TemplateModule
{
    public static IServiceCollection AddTemplateModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<TemplateDbContext>(o => TemplateDbContext.Configure(o, connectionString));
        services.AddScoped<ITemplateQueries, TemplateQueries>();
        services.AddScoped<IModuleDatabase, TemplateModuleDatabase>();
        return services;
    }
}

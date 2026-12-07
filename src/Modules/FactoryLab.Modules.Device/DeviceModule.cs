using FactoryLab.Contracts.Modules;
using FactoryLab.Modules.Device.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace FactoryLab.Modules.Device;

public static class DeviceModule
{
    public static IServiceCollection AddDeviceModule(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<DeviceDbContext>(o => DeviceDbContext.Configure(o, connectionString));
        services.AddScoped<IDeviceQueries, DeviceQueries>();
        services.AddScoped<IModuleDatabase, DeviceModuleDatabase>();
        return services;
    }
}

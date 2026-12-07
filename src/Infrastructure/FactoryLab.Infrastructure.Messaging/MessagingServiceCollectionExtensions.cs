using FactoryLab.Infrastructure.Messaging.Amqp;
using FactoryLab.Infrastructure.Messaging.Mqtt;
using FactoryLab.Simulation.Core.Runtime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FactoryLab.Infrastructure.Messaging;

public static class MessagingServiceCollectionExtensions
{
    public static IServiceCollection AddFactoryLabAmqp(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqOptions>().Bind(configuration.GetSection(RabbitMqOptions.Section));
        services.AddSingleton<RabbitMqConnection>();
        services.AddSingleton<IAmqpPublisher, AmqpPublisher>();
        return services;
    }

    public static IServiceCollection AddFactoryLabMqtt(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MqttOptions>().Bind(configuration.GetSection(MqttOptions.Section));
        services.AddSingleton<IDeviceConnectionFactory, MqttDeviceConnectionFactory>();
        return services;
    }
}

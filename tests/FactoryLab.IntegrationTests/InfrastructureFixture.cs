using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace FactoryLab.IntegrationTests;

/// <summary>
/// Real PostgreSQL + RabbitMQ (built from docker/rabbitmq/Dockerfile, i.e. with the MQTT plugin) for the whole test run.
/// </summary>
public sealed class InfrastructureFixture : IAsyncLifetime
{
    public const string User = "factorylab";
    public const string Password = "integration-test-password";
    private const int MqttPort = 1883;

    private IFutureDockerImage? _rabbitImage;
    private PostgreSqlContainer? _postgres;
    private RabbitMqContainer? _rabbit;

    public string RabbitHost => _rabbit!.Hostname;
    public int AmqpPort => _rabbit!.GetMappedPublicPort(5672);
    public int MqttPublicPort => _rabbit!.GetMappedPublicPort(MqttPort);
    public string PostgresServerConnectionString => _postgres!.GetConnectionString();

    public async Task InitializeAsync()
    {
        _rabbitImage = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(Path.Combine(CommonDirectoryPath.GetSolutionDirectory().DirectoryPath, "docker", "rabbitmq"))
            .WithDockerfile("Dockerfile")
            .WithName("factorylab-rabbitmq-test:4.3.8")
            .WithCleanUp(false)
            .Build();
        await _rabbitImage.CreateAsync();

        _postgres = new PostgreSqlBuilder("postgres:17.12-alpine")
            .WithUsername(User)
            .WithPassword(Password)
            .WithDatabase("postgres")
            .Build();
        _rabbit = new RabbitMqBuilder(_rabbitImage)
            .WithUsername(User)
            .WithPassword(Password)
            .WithPortBinding(MqttPort, true)
            .Build();
        await Task.WhenAll(_postgres.StartAsync(), _rabbit.StartAsync());
    }

    /// <summary>A fresh database per test class keeps tests independent while sharing one container.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = $"fl_{Guid.NewGuid():N}";
        await using var connection = new Npgsql.NpgsqlConnection(PostgresServerConnectionString);
        await connection.OpenAsync();
        await using var cmd = new Npgsql.NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
        await cmd.ExecuteNonQueryAsync();
        return new Npgsql.NpgsqlConnectionStringBuilder(PostgresServerConnectionString) { Database = name }.ConnectionString;
    }

    public Dictionary<string, string?> RabbitSettings(string clientName) => new()
    {
        ["RabbitMq:HostName"] = RabbitHost,
        ["RabbitMq:Port"] = AmqpPort.ToString(),
        ["RabbitMq:UserName"] = User,
        ["RabbitMq:Password"] = Password,
        ["RabbitMq:ClientName"] = clientName,
        ["Mqtt:Host"] = RabbitHost,
        ["Mqtt:Port"] = MqttPublicPort.ToString(),
        ["Mqtt:UserName"] = User,
        ["Mqtt:Password"] = Password,
    };

    public async Task DisposeAsync()
    {
        if (_rabbit is not null) await _rabbit.DisposeAsync();
        if (_postgres is not null) await _postgres.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class InfrastructureCollection : ICollectionFixture<InfrastructureFixture>
{
    public const string Name = "infrastructure";
}

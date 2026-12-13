using System.Diagnostics;
using FactoryLab.Infrastructure.Messaging;
using FactoryLab.Infrastructure.Messaging.Mqtt;
using FactoryLab.Simulation.Core.Runtime;
using FactoryLab.Simulation.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FactoryLab.UnitTests.Messaging;

/// <summary>
/// External MQTT brokers are off by default (ADR-0003): the Worker may only connect to an allowlisted host,
/// so a wrong or malicious Mqtt:Host cannot turn the simulator into a network probe or send telemetry elsewhere.
/// </summary>
public sealed class MqttHostAllowlistTests
{
    // ---- The rule ----

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("rabbitmq")]
    [InlineData("LOCALHOST")]
    [InlineData("RabbitMQ")]
    public void Default_allowlist_accepts_the_local_and_compose_broker(string host) =>
        new MqttOptions { Host = host }.EnsureHostAllowed();

    [Theory]
    [InlineData("broker.example.com")]
    [InlineData("test.mosquitto.org")]
    [InlineData("10.0.0.5")]
    [InlineData("127.0.0.2")]
    [InlineData("0.0.0.0")]
    [InlineData("::1")]
    [InlineData("localhost.attacker.net")] // prefix match would be a bypass
    [InlineData("attacker-rabbitmq")]       // suffix match would be a bypass
    [InlineData("rabbitmq.attacker.net")]
    [InlineData(" localhost")]              // no trimming: the value must match exactly
    [InlineData("")]
    public void Default_allowlist_rejects_any_other_host(string host)
    {
        var error = Assert.Throws<InvalidOperationException>(() => new MqttOptions { Host = host }.EnsureHostAllowed());

        Assert.Contains($"'{host}'", error.Message);
        Assert.Contains("Mqtt:AllowedHosts", error.Message);
        Assert.Contains("Mqtt:ExternalBrokerEnabled", error.Message);
    }

    [Fact]
    public void A_configured_allowlist_replaces_the_default_one()
    {
        var options = new MqttOptions { AllowedHosts = ["mqtt.lab.local"] };

        options.Host = "mqtt.lab.local";
        options.EnsureHostAllowed();
        options.Host = "MQTT.LAB.LOCAL";
        options.EnsureHostAllowed();

        // Listing hosts is an explicit choice: the defaults are not added back silently.
        options.Host = "localhost";
        Assert.Throws<InvalidOperationException>(options.EnsureHostAllowed);
    }

    [Theory]
    [InlineData("broker.example.com")]
    [InlineData("10.0.0.5")]
    public void Enabling_external_brokers_allows_any_host(string host) =>
        new MqttOptions { Host = host, ExternalBrokerEnabled = true }.EnsureHostAllowed();

    [Fact]
    public void External_brokers_are_disabled_by_default()
    {
        var options = new MqttOptions();

        Assert.False(options.ExternalBrokerEnabled);
        Assert.Empty(options.AllowedHosts);
        Assert.Equal(["localhost", "127.0.0.1", "rabbitmq"], MqttOptions.DefaultAllowedHosts);
    }

    // ---- Where it is enforced ----

    [Fact]
    public void Connection_factory_refuses_a_host_outside_the_allowlist()
    {
        var options = Options.Create(new MqttOptions { Host = "broker.example.com" });

        Assert.Throws<InvalidOperationException>(() => new MqttDeviceConnectionFactory(options, NullLoggerFactory.Instance));
    }

    [Fact]
    public async Task Worker_fails_at_startup_before_any_network_connection()
    {
        // RabbitMQ points at TEST-NET-1 (RFC 5737, never routable): reaching it would hang until a timeout,
        // so failing fast shows the check runs before the Worker opens any connection.
        using var host = BuildWorker(new()
        {
            ["Mqtt:Host"] = "broker.example.com",
            ["RabbitMq:HostName"] = "192.0.2.1",
        });
        var stopwatch = Stopwatch.StartNew();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync());

        Assert.Contains("'broker.example.com'", error.Message);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Startup took {stopwatch.Elapsed}");
    }

    [Fact]
    public void Worker_accepts_an_external_host_listed_through_configuration()
    {
        // Same keys as the documented environment variables Mqtt__AllowedHosts__0 / Mqtt__ExternalBrokerEnabled.
        using var allowlisted = BuildWorker(new() { ["Mqtt:Host"] = "mqtt.lab.local", ["Mqtt:AllowedHosts:0"] = "mqtt.lab.local" });
        Assert.IsType<MqttDeviceConnectionFactory>(allowlisted.Services.GetRequiredService<IDeviceConnectionFactory>());

        using var enabled = BuildWorker(new() { ["Mqtt:Host"] = "broker.example.com", ["Mqtt:ExternalBrokerEnabled"] = "true" });
        Assert.IsType<MqttDeviceConnectionFactory>(enabled.Services.GetRequiredService<IDeviceConnectionFactory>());
    }

    private static IHost BuildWorker(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.Services.AddSimulationWorker(builder.Configuration);
        return builder.Build();
    }
}

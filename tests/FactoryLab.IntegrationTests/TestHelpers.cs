using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FactoryLab.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MQTTnet;
using MQTTnet.Protocol;

namespace FactoryLab.IntegrationTests;

/// <summary>External MQTT subscriber, as an MES / IoT receiver would use it.</summary>
public sealed class TestSubscriber : IAsyncDisposable
{
    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    public ConcurrentQueue<(string Topic, string Payload, bool Retain, DateTimeOffset At)> Messages { get; } = new();

    public static async Task<TestSubscriber> ConnectAsync(InfrastructureFixture infra, string filter)
    {
        var s = new TestSubscriber();
        s._client.ApplicationMessageReceivedAsync += e =>
        {
            s.Messages.Enqueue((e.ApplicationMessage.Topic, Encoding.UTF8.GetString(e.ApplicationMessage.Payload), e.ApplicationMessage.Retain, DateTimeOffset.UtcNow));
            return Task.CompletedTask;
        };
        await s._client.ConnectAsync(new MqttClientOptionsBuilder()
            .WithTcpServer(infra.RabbitHost, infra.MqttPublicPort)
            .WithClientId($"it-sub-{Guid.NewGuid():N}")
            .WithCredentials(InfrastructureFixture.User, InfrastructureFixture.Password)
            .WithCleanSession(true)
            .Build());
        await s._client.SubscribeAsync(filter, MqttQualityOfServiceLevel.AtLeastOnce);
        return s;
    }

    public async ValueTask DisposeAsync()
    {
        if (_client.IsConnected) await _client.DisconnectAsync();
        _client.Dispose();
    }
}

public static class Wait
{
    public static async Task UntilAsync(Func<Task<bool>> condition, TimeSpan timeout, string because)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(200);
        }
        Assert.Fail($"Timed out after {timeout}: {because}");
    }

    public static Task UntilAsync(Func<bool> condition, TimeSpan timeout, string because) =>
        UntilAsync(() => Task.FromResult(condition()), timeout, because);
}

public sealed class ApiFactory(string connectionString, IReadOnlyDictionary<string, string?> settings) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:FactoryLab", connectionString);
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
    }
}

public static class HttpJson
{
    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(FactoryLabJson.Options))!;

    public static Task<HttpResponseMessage> PostJsonAsync<T>(this HttpClient client, string url, T body, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: FactoryLabJson.Options) };
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        return client.SendAsync(request);
    }

    public static JsonElement Json(string payload) => JsonDocument.Parse(payload).RootElement;
}

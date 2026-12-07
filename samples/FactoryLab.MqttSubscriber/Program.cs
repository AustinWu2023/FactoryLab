// 外部 MQTT 訂閱者範例：模擬 MES / IoT 接收端，驗證 topic 與 payload，並偵測重複、跳號與亂序。
// 用法：dotnet run --project samples/FactoryLab.MqttSubscriber -- [host] [port] [user] [password] [topicFilter] [seconds]
using System.Text;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Protocol;

var host = args.ElementAtOrDefault(0) ?? "localhost";
var port = int.Parse(args.ElementAtOrDefault(1) ?? "1883");
var user = args.ElementAtOrDefault(2) ?? Environment.GetEnvironmentVariable("MQTT_USER") ?? "factorylab";
var password = args.ElementAtOrDefault(3) ?? Environment.GetEnvironmentVariable("MQTT_PASSWORD") ?? "";
var filter = args.ElementAtOrDefault(4) ?? "factory/#";
var seconds = int.Parse(args.ElementAtOrDefault(5) ?? "0");

var lastSequence = new Dictionary<string, long>();
var seenIds = new HashSet<string>();
long total = 0, duplicates = 0, gaps = 0, outOfOrder = 0;

var factory = new MqttClientFactory();
using var client = factory.CreateMqttClient();
client.ApplicationMessageReceivedAsync += e =>
{
    total++;
    var topic = e.ApplicationMessage.Topic;
    var json = Encoding.UTF8.GetString(e.ApplicationMessage.Payload);
    var note = "";
    try
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("messageId", out var id) && !seenIds.Add(id.GetString()!)) { duplicates++; note = " [DUPLICATE]"; }
        else if (root.TryGetProperty("sequence", out var seqEl) && root.TryGetProperty("deviceId", out var dev))
        {
            var key = $"{root.GetProperty("runId").GetString()}:{dev.GetString()}";
            var seq = seqEl.GetInt64();
            if (lastSequence.TryGetValue(key, out var last))
            {
                if (seq < last) { outOfOrder++; note = $" [OUT-OF-ORDER after {last}]"; }
                else if (seq > last + 1) { gaps++; note = $" [GAP {last + 1}..{seq - 1}]"; }
            }
            lastSequence[key] = Math.Max(seq, last);
        }
    }
    catch (JsonException) { note = " [INVALID JSON]"; }
    var retained = e.ApplicationMessage.Retain ? " (retained)" : "";
    Console.WriteLine($"{DateTimeOffset.Now:HH:mm:ss.fff} {topic}{retained}{note}\n  {json}");
    return Task.CompletedTask;
};

var options = factory.CreateClientOptionsBuilder()
    .WithTcpServer(host, port)
    .WithClientId($"factorylab-subscriber-{Guid.NewGuid():N}")
    .WithCredentials(user, password)
    .WithCleanSession(true)
    .Build();
await client.ConnectAsync(options);
await client.SubscribeAsync(filter, MqttQualityOfServiceLevel.AtLeastOnce);
Console.WriteLine($"Subscribed to '{filter}' on {host}:{port}. Ctrl+C to stop.");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
if (seconds > 0) cts.CancelAfter(TimeSpan.FromSeconds(seconds));
try { await Task.Delay(Timeout.Infinite, cts.Token); } catch (OperationCanceledException) { }

Console.WriteLine($"Summary: total={total} duplicates={duplicates} gaps={gaps} outOfOrder={outOfOrder}");
await client.DisconnectAsync();

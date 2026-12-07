# Samples

| 路徑 | 說明 |
|---|---|
| `FactoryLab.MqttSubscriber/` | 外部 MQTT 訂閱者（模擬 MES/IoT 接收端），列出收到的訊息並偵測重複、跳號、亂序。 |
| `scenarios/*.json` | 範例劇本，可直接 `POST /api/v1/scenarios`。 |

```bash
# 訂閱全部設備 75 秒（帳密來自 .env）
dotnet run --project samples/FactoryLab.MqttSubscriber -- localhost 1883 factorylab <RABBITMQ_PASSWORD> 'factory/#' 75

# 匯入範例劇本
curl -X POST http://127.0.0.1:5080/api/v1/scenarios -H 'content-type: application/json' \
     -d @samples/scenarios/receiver-robustness.json
```

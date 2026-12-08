# API 與 MQTT

[← 回到 README](../README.md)

## REST API（`/api/v1`）

完整規格可在啟動後到 http://127.0.0.1:5080/swagger 查看。

| 資源 | 端點 |
|---|---|
| 工廠 / 產線 / 工作站 | `factories`、`factories/{id}/lines`、`lines/{id}`、`lines/{id}/stations`、`stations/{id}`（CRUD） |
| 模板 | `templates`（GET/POST）、`templates/{id}`（GET/DELETE）、`templates/{id}/versions`（POST 新版本） |
| 設備 | `devices`（CRUD，上限 100 台） |
| 劇本 | `scenarios`（CRUD） |
| 模擬 | `POST simulation-runs`（需 `Idempotency-Key`，回 202）、`GET simulation-runs`、`GET simulation-runs/{id}`、`POST simulation-runs/{id}/stop` |
| Worker | `GET simulation/workers` |
| 監控 | `GET monitoring/devices?runId=`；SignalR hub `/hubs/monitoring` |

錯誤一律回 `application/problem+json`（驗證錯誤含 `errors` 字典；400 / 404 / 409）。

### 範例：用 API 啟動模擬

```bash
# 啟動示範劇本（回 202 與 runId）；scenarioId 為 seed 建立的「CNC failure demo」，deviceIds 省略 = 全部啟用中的設備
curl -s -X POST http://127.0.0.1:5080/api/v1/simulation-runs \
  -H 'Content-Type: application/json' -H "Idempotency-Key: $(uuidgen)" \
  -d '{"scenarioId":"00000000-0000-0000-0000-000000005001"}'

# 查詢狀態與計數
curl -s http://127.0.0.1:5080/api/v1/simulation-runs/<runId>
```

## MQTT

Topic：`factory/{factory}/{line}/{device}/{telemetry|status|alarm|heartbeat|production}`（代入的是代號，例如 `factory/F1/L1/CNC-001/telemetry`）。

MQTT 的 `/` 對應 AMQP routing key 的 `.`，因此所有代號只允許 `[A-Za-z0-9_-]`。路由圖見[操作手冊](operations.md#3-外部接收端驗證)。

```json
{
  "schemaVersion": 1,
  "messageId": "<runId>:CNC-001:42",
  "runId": "<runId>",
  "deviceId": "CNC-001",
  "timestamp": "2026-12-07T08:00:04.200+00:00",
  "sequence": 42,
  "status": "Running",
  "data": { "spindleSpeed": 11850.3, "temperature": 42.1, "partCount": 17 }
}
```

- telemetry：QoS 依設定（0/1），不 retain；status：retain；Last Will 寫入 status（retain，`connection` 為離線狀態）。
- QoS 2 不支援（明確拒絕）。

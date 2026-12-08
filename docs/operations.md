# 操作手冊

## 1. 啟動與停止

```bash
cp .env.example .env              # 第一次：修改 POSTGRES_PASSWORD、RABBITMQ_PASSWORD
docker compose up -d --build
docker compose ps                 # postgres / rabbitmq / api 為 healthy，worker / web 為 running
docker compose logs -f api worker # 追蹤日誌
docker compose down               # 停止（保留資料）
docker compose down -v            # 停止並刪除資料 volume（不可復原）
```

| 服務 | 位址 |
|---|---|
| Web 管理介面 | http://127.0.0.1:5081 |
| API / Swagger | http://127.0.0.1:5080/swagger |
| 健康檢查 | http://127.0.0.1:5080/health/live 、 `/health/ready` |
| RabbitMQ 管理介面 | http://127.0.0.1:15672 （帳密取自 `.env`） |
| MQTT | `127.0.0.1:1883`（帳密同 RabbitMQ） |
| PostgreSQL | `127.0.0.1:5432` |

首次啟動會自動 migration 並建立示範資料（工廠 F1、產線 L1、CNC-001 / PLC-001 / SENSOR-001、劇本「CNC failure demo」）。

啟動順序由 healthcheck 控制：postgres、rabbitmq → api（migration + seed + 拓撲宣告）→ worker、web。

```mermaid
flowchart LR
    pg[("postgres")] --> api["api<br/>migration + seed + 拓撲宣告"]
    rmq["rabbitmq<br/>+ MQTT plugin"] --> api
    rmq --> worker["worker"]
    api --> worker
    api --> web["web"]
```

## 2. 典型流程（Web）

1. 開啟 http://127.0.0.1:5081 。
2. **工廠**：確認示範工廠 F1 / 產線 L1，或新增自己的層級。
3. **模板**：使用內建 CNC / PLC / SENSOR，或建立自訂模板（新增版本不影響既有設備）。
4. **設備**：選模板版本、工作站、QoS、發送間隔（100 ms 倍數）。
5. **劇本**：建立或匯入 `samples/scenarios/*.json`。
6. **模擬**：選劇本 / 設備後啟動；狀態依序為 Pending → Running → Completed（或 Stopped / Failed / Interrupted）。
7. **Dashboard / Run 詳細頁**：每秒更新設備狀態、計數器（published / failed / dropped / duplicated / queueFullDropped）。

## 3. 外部接收端驗證

```bash
dotnet run --project samples/FactoryLab.MqttSubscriber -- localhost 1883 factorylab <密碼> 'factory/#' 90
```

訂閱者會標示重複（duplicate）、跳號（gap）、亂序（out-of-order），以及 Last Will（設備離線）。
以示範劇本「CNC failure demo」實測可觀察到上述各類事件。

MQTT 訊息的路由（`/` 對應 AMQP routing key 的 `.`）：

```mermaid
flowchart LR
    dev["CNC-001"] -- "factory/F1/L1/CNC-001/telemetry" --> t{{"amq.topic"}}
    t -- "routing key<br/>factory.F1.L1.CNC-001.telemetry" --> mon[["factorylab.api.monitoring<br/>上限 10000 / drop-head"]]
    t -- "factory/#" --> ext(["外部 MQTT 訂閱者"])
    mon --> api["API 監控 → DB snapshot + SignalR"]
```

## 4. 健康檢查與監看

| 端點 | 說明 |
|---|---|
| `GET /health/live` | 程序存活 |
| `GET /health/ready` | PostgreSQL 與 RabbitMQ 可連線 |
| `GET /api/v1/simulation/workers` | 最近 heartbeat 時間、active run |
| RabbitMQ 管理介面 `:15672` | 佇列深度；`*.dlq` 應為空 |

## 5. 故障處理

| 症狀 | 處理 |
|---|---|
| Run 停在 Pending 超過 60 秒 | Worker 未啟動或無法連 RabbitMQ；Run 會被標記 Interrupted。檢查 `docker compose logs worker` |
| Run 變成 Interrupted | 超過 30 秒未收到 Worker heartbeat（Worker 當機或重啟）。Worker 不續跑，請重新啟動新的 run |
| 啟動回 409 | 已有 active run，或同一個 Idempotency-Key 搭配不同內容 |
| 發布失敗計數上升 | MQTT 連線中斷；Worker 每 5 秒重連，期間不緩衝訊息 |
| `*.dlq` 有訊息 | 處理失敗超過 5 次；檢查 API / Worker 日誌找出原因後，可從管理介面手動移回或清除 |
| Web 頁面出現錯誤橫幅、資料載不出來 | 確認 api 容器 healthy；Web 透過 `Api__BaseUrl` 存取 API |

## 6. 資料庫

- 每個模組獨立 schema：`factory`、`template`、`device`、`scenario`、`simulation`、`monitoring`。
- 只做 migration：`dotnet FactoryLab.Api.dll --migrate-only`（或在本機 `dotnet run --project src/Hosts/FactoryLab.Api -- --migrate-only`）。
- 新增 migration（以 Device 模組為例）：

```bash
dotnet tool restore
dotnet ef migrations add <Name> \
  --project src/Modules/FactoryLab.Modules.Device \
  --context DeviceDbContext --output-dir Migrations
```

## 7. 安全注意事項

- 預設只綁定 `127.0.0.1`；若改 `BIND_ADDRESS=0.0.0.0`，請自行加上網路隔離。MVP 未實作使用者驗證。
- `.env` 不可提交；正式環境應為 API、Worker、外部訂閱者分別建立 RabbitMQ 帳號與權限。
- 連外部 MQTT broker 需 `Mqtt__ExternalBrokerEnabled=true` 或將 host 加入 `Mqtt__AllowedHosts`；僅限已授權的測試環境。

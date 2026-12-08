# FactoryLab

> **FactoryLab** is an industrial device data simulator. Virtual CNC, PLC and sensor devices publish telemetry over MQTT, driven by scripted scenarios that can inject faults such as duplicates, sequence gaps, out-of-order messages and device disconnects, so you can test how robust your MES / IoT receiving system really is.
> Built with .NET 10 (modular monolith, FastEndpoints), Blazor Server, RabbitMQ (AMQP + MQTT plugin) and PostgreSQL, using the outbox/inbox pattern for reliable messaging. Runs locally with a single `docker compose up`. An optional assistant lets you ask about devices and live data in plain language, answered by a local LLM (Ollama) through read-only tool calls.

工業設備資料模擬平台（MVP，Phase 0–3）。以虛擬 CNC / PLC / Sensor 設備透過 MQTT 發送遙測，並以 AMQP 控制模擬生命週期，供接收端系統做功能與穩健性測試。

> 本工具僅供本機或使用者授權的測試環境使用；預設只綁定 `127.0.0.1`，且不連外部 MQTT broker（見 [ADR-0003](docs/adr/0003-messaging-topology.md)）。

**目錄**：[畫面](#畫面) · [架構](#架構) · [技術堆疊](#技術堆疊) · [需求](#需求) · [一鍵啟動](#一鍵啟動) · [本機開發](#本機開發) · [快速體驗](#快速體驗) · [模擬生命週期](#模擬生命週期) · [API](#apiapiv1) · [MQTT](#mqtt) · [限制](#限制mvp) · [設備問答助理](#設備問答助理選用) · [測試](#測試) · [CI 與分支流程](#ci-與分支流程) · [授權](#授權)

## 畫面

總覽：Worker 狀態、目前執行進度與各設備即時數值（透過 SignalR 每秒更新）。

![總覽 Dashboard](docs/images/dashboard.png)

執行詳情：發送計數、劇本注入的故障，以及設備斷線（MQTT Last Will）即時反映。

![模擬執行詳情](docs/images/run-detail.png)

設備問答（選用）：用對話查詢設備、即時數值與模擬執行，由本地 LLM 呼叫唯讀工具取得資料（見[設備問答助理](#設備問答助理選用)）。

![設備問答](docs/images/assistant.gif)

## 架構

### 技術堆疊

| 類別 | 技術 |
|---|---|
| 執行環境 | .NET 10（C#）、ASP.NET Core |
| API | FastEndpoints 9（REST + Swagger）、FluentValidation、SignalR |
| 前端 | Blazor Server（Interactive Server） |
| 資料庫 | PostgreSQL 17、EF Core 10（Npgsql，每個模組一個 schema） |
| 訊息 | RabbitMQ 4（AMQP + MQTT plugin）、RabbitMQ.Client 7、MQTTnet 5、Outbox / Inbox 模式 |
| AI 助理（選用） | Ollama（本地 LLM）、Microsoft.Extensions.AI、OllamaSharp、Markdig |
| 測試 | xUnit、Testcontainers（PostgreSQL / RabbitMQ）、NetArchTest（架構規則） |
| 部署 / CI | Docker Compose、GitHub Actions（建置、測試、映像檔、煙霧測試） |

套件的確切版本集中在 [`Directory.Packages.props`](Directory.Packages.props)。

### 系統架構

```mermaid
flowchart LR
    user(["使用者"]) --> web["Blazor Web<br/>:5081"]
    web -- "HTTP / SignalR" --> api["API :5080<br/>FastEndpoints<br/>Modular Monolith"]
    api <--> db[("PostgreSQL<br/>每模組一個 schema")]

    subgraph mq["RabbitMQ 4.x"]
        cmd{{"factorylab.commands"}}
        evt{{"factorylab.events"}}
        topic{{"amq.topic<br/>MQTT plugin :1883"}}
    end

    api -- "StartSimulation / Stop<br/>（Outbox）" --> cmd
    cmd --> worker["Simulation Worker"]
    worker -- "Started / Progress / Completed<br/>Heartbeat" --> evt
    evt -- "Inbox 去重" --> api
    worker -- "MQTT（每台設備一個 client）" --> topic
    topic -- "monitoring queue" --> api
    topic --> ext(["外部訂閱者 / 接收端系統"])
```

### 專案相依

```mermaid
flowchart TB
    subgraph hosts["Hosts"]
        Api["FactoryLab.Api"]
        Worker["FactoryLab.Simulation.Worker"]
        Web["FactoryLab.Web"]
        Assistant["FactoryLab.Assistant"]
    end
    subgraph modules["Modules（互不引用）"]
        M1["Factory"]
        M2["Template"]
        M3["Device"]
        M4["Scenario"]
        M5["Simulation"]
        M6["Monitoring"]
    end
    Core["Simulation.Core<br/>（純函式庫）"]
    Msg["Infrastructure.Messaging"]
    Contracts["Contracts + SharedKernel"]

    Api --> modules
    Api --> Msg
    Worker --> Core
    Worker --> Msg
    Web --> Contracts
    Assistant --> Contracts
    Worker --> Contracts
    modules --> Contracts
    M2 & M3 & M4 & M5 --> Core
    M5 & M6 --> Msg
    Msg --> Core
    Core --> Contracts
```

| 專案 | 說明 |
|---|---|
| `src/Hosts/FactoryLab.Api` | Composition root；REST API、SignalR hub、DB 初始化、Outbox 派送、事件消費 |
| `src/Hosts/FactoryLab.Simulation.Worker` | 執行模擬、每台設備一個 MQTT client、心跳 |
| `src/Hosts/FactoryLab.Web` | Blazor Server 管理介面（只透過 API 存取） |
| `src/Hosts/FactoryLab.Assistant` | 選用的設備問答助理：本地 LLM（Ollama）+ 唯讀 Tool Use，只透過 HTTP 讀取 API |
| `src/Modules/*` | Factory / Template / Device / Scenario / Simulation / Monitoring 六個模組 |
| `src/Simulation/FactoryLab.Simulation.Core` | 純模擬引擎、產生器、狀態機、驗證器 |
| `src/Shared/*` | SharedKernel、Contracts（訊息、DTO、模組介面） |
| `src/Infrastructure/FactoryLab.Infrastructure.Messaging` | RabbitMQ.Client / MQTTnet 封裝 |
| `samples/FactoryLab.MqttSubscriber` | 外部訂閱範例（偵測重複、跳號、亂序、LWT） |
| `samples/scenarios` | 範例劇本 JSON，可直接 `POST /api/v1/scenarios` 匯入（見 [samples/README.md](samples/README.md)） |

設計決策見 [docs/adr](docs/adr/README.md)，操作說明見 [docs/operations.md](docs/operations.md)，進度見 [docs/checklist.md](docs/checklist.md)。

## 需求

- .NET SDK 10.0.404（`global.json` 鎖定）
- Docker（Compose v2）— 一鍵啟動與整合測試需要

## 一鍵啟動

```bash
cp .env.example .env        # 修改密碼
docker compose up -d --build
docker compose ps           # 5 個服務皆應為 healthy / running
```

| 服務 | 位址 |
|---|---|
| Web 管理介面 | http://127.0.0.1:5081 |
| API / Swagger | http://127.0.0.1:5080/swagger |
| 健康檢查 | http://127.0.0.1:5080/health/live 、 `/health/ready` |
| RabbitMQ 管理介面 | http://127.0.0.1:15672 （帳密取自 `.env`） |
| MQTT | `127.0.0.1:1883`（帳密同 RabbitMQ） |
| PostgreSQL | `127.0.0.1:5432` |

啟動順序由 healthcheck 控制：postgres、rabbitmq → api（migration + seed + 拓撲宣告）→ worker、web（圖見 [docs/operations.md](docs/operations.md#1-啟動與停止)）。

首次啟動會自動 migration 並建立示範資料（工廠 F1、產線 L1、CNC-001 / PLC-001 / SENSOR-001、劇本「CNC failure demo」）。

停止：`docker compose down`（保留資料）；`docker compose down -v` 會**刪除**資料 volume。

## 本機開發

```bash
docker compose up -d postgres rabbitmq
dotnet run --project src/Hosts/FactoryLab.Api
dotnet run --project src/Hosts/FactoryLab.Simulation.Worker
dotnet run --project src/Hosts/FactoryLab.Web
dotnet run --project src/Hosts/FactoryLab.Assistant   # 選用，需要 Ollama，見下方「設備問答助理」
```

連線字串與帳密以環境變數或 user-secrets 覆寫（`ConnectionStrings__Postgres`、`RabbitMq__Password`、`Mqtt__Password` 等）。

## 快速體驗

```bash
# 另一個終端機：外部訂閱 90 秒（密碼取自 .env 的 RABBITMQ_PASSWORD）
dotnet run --project samples/FactoryLab.MqttSubscriber -- localhost 1883 factorylab <密碼> 'factory/#' 90

# 啟動示範劇本（回 202 與 runId）；scenarioId 為 seed 建立的「CNC failure demo」，deviceIds 省略 = 全部啟用中的設備
curl -s -X POST http://127.0.0.1:5080/api/v1/simulation-runs \
  -H 'Content-Type: application/json' -H "Idempotency-Key: $(uuidgen)" \
  -d '{"scenarioId":"00000000-0000-0000-0000-000000005001"}'

# 查詢狀態與計數
curl -s http://127.0.0.1:5080/api/v1/simulation-runs/<runId>
```

更完整步驟見 [docs/operations.md](docs/operations.md)。

## 模擬生命週期

```mermaid
sequenceDiagram
    autonumber
    actor U as 使用者 / Web
    participant A as API
    participant D as PostgreSQL
    participant R as RabbitMQ
    participant W as Worker
    participant S as 外部訂閱者

    U->>A: POST /simulation-runs（Idempotency-Key）
    A->>D: 同一 transaction 寫入 run（Pending）+ outbox
    A-->>U: 202 Accepted（runId）
    A->>R: Outbox 派送 StartSimulation（publisher confirm）
    R->>W: StartSimulation
    W->>R: SimulationStarted
    R->>A: 事件（Inbox 去重）→ Running
    loop 每個發送間隔
        W->>R: MQTT telemetry / status / alarm
        R->>S: 轉送給訂閱者
        R->>A: monitoring queue → 每秒推送 SignalR
    end
    W->>R: WorkerHeartbeat（每 5 秒）
    U->>A: POST /simulation-runs/{id}/stop
    A->>R: StopSimulation（Outbox）
    R->>W: StopSimulation
    W->>R: SimulationStopped
    R->>A: 事件 → Stopped
```

Run 狀態（terminal 狀態不可再變）：

```mermaid
stateDiagram-v2
    [*] --> Pending
    Pending --> Running: Worker 回報 Started
    Pending --> Stopping: 使用者停止
    Pending --> Stopped
    Pending --> Failed: 驗證失敗 / 派送失敗
    Pending --> Interrupted: 60 秒未啟動
    Running --> Stopping: 使用者停止
    Running --> Completed: 時間到
    Running --> Stopped
    Running --> Failed
    Running --> Interrupted: 30 秒無 heartbeat
    Stopping --> Stopped
    Stopping --> Completed
    Stopping --> Failed
    Stopping --> Interrupted
    Completed --> [*]
    Stopped --> [*]
    Failed --> [*]
    Interrupted --> [*]
```

## API（`/api/v1`）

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

## MQTT

Topic：`factory/{factory}/{line}/{device}/{telemetry|status|alarm|heartbeat|production}`（代入的是代號，例如 `factory/F1/L1/CNC-001/telemetry`）。

MQTT 的 `/` 對應 AMQP routing key 的 `.`，因此所有代號只允許 `[A-Za-z0-9_-]`。路由圖見 [docs/operations.md](docs/operations.md#3-外部接收端驗證)。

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

## 限制（MVP）

| 項目 | 上限 |
|---|---|
| 設備數 | 100 |
| 同時 active run | 1（DB 唯一索引保證） |
| Worker | 1 個 instance |
| 發送間隔 | ≥ 100 ms，且為 100 的倍數 |
| 單次 run 長度 | 3600 秒 |

Worker 重啟不續跑；保證為「至少一次 + 冪等處理」，不是 exactly-once。

## 設備問答助理（選用）

Web 的「設備問答」頁（`/assistant`）可以用對話查詢設備、即時數值與模擬執行，例如「目前有哪些設備？」「有沒有設備斷線？」。每則回答下方會列出模型查詢了哪些工具，以及使用的模型與耗時（操作畫面見[畫面](#畫面)）。

```mermaid
flowchart LR
    web["Blazor Web :5081<br/>/assistant"] -- "POST /api/v1/assistant/chat" --> asst["FactoryLab.Assistant :5082"]
    asst -- "Tool Use（function calling）" --> llm["Ollama :11434<br/>本地模型"]
    asst -- "唯讀 GET /api/v1/*" --> api["FactoryLab.Api :5080"]
```

- **獨立的 host**：不引用任何模組、資料庫或 RabbitMQ，只透過公開 API 讀取資料（由架構測試保證）。沒啟動時，其他功能照常運作。
- **唯讀**：模型只能呼叫 `list_factories`、`list_devices`、`get_device`、`get_live_status`、`list_simulation_runs` 這幾個工具；新增、修改或啟動模擬會請使用者到對應頁面操作。
- **無狀態**：對話紀錄存在 Web 頁面，每次提問都送出完整對話（最多保留最近 20 則）。
- **限制**：即時數值只有每台設備「最近一筆」遙測，系統不保存歷史，所以無法回答趨勢類問題。

需求：[Ollama](https://ollama.com) 已啟動，並已下載一個支援 tools 的模型（預設 `qwen3.6:35b-a3b`，可用 `ollama show <model>` 確認 Capabilities 有 `tools`）。

```bash
# 本機開發
dotnet run --project src/Hosts/FactoryLab.Assistant

# Docker：assistant 屬於 compose profile，預設不啟動
docker compose --profile assistant up -d --build
```

| 設定 | 預設值 | 說明 |
|---|---|---|
| `Ollama__Endpoint` | `http://localhost:11434`（Docker：`http://host.docker.internal:11434`） | Ollama 位址 |
| `Ollama__Model` | `qwen3.6:35b-a3b` | 模型名稱 |
| `Ollama__Think` | `false` | 開啟推理模式：較慢，但多步驟問題比較準 |
| `Assistant__ApiBaseUrl` | `http://localhost:5080` | FactoryLab API 位址 |
| Web 的 `Assistant__BaseUrl` | `http://localhost:5082` | Web 連到 Assistant 的位址 |

## 測試

```bash
dotnet test tests/FactoryLab.UnitTests          # 快速
dotnet test tests/FactoryLab.ArchitectureTests  # 快速
dotnet test tests/FactoryLab.IntegrationTests   # 需要 Docker（Testcontainers）
scripts/smoke-test.sh                           # 對已啟動的 docker compose stack 做煙霧測試（需 curl、jq）
```

煙霧測試會檢查 API ready、Web、Worker heartbeat、demo 設備，並啟動一個 10 秒的模擬，確認它 `Completed`、有發送訊息且資料經 MQTT 進到監控。可傳入其他位址：`scripts/smoke-test.sh http://127.0.0.1:5080 http://127.0.0.1:5081`。

## CI 與分支流程

CI（`.github/workflows/ci.yml`）不執行負載測試。PR 一律觸發；push 只在 `main` 觸發；同一個 PR 有新 commit 時會取消舊的 run：

```mermaid
flowchart LR
    pr(["PR / push main"]) --> fast["build-and-fast-tests<br/>Unit + Architecture"]
    fast --> integ["integration-tests<br/>Testcontainers"]
    fast --> img["docker-images<br/>compose build"]
    fast --> smoke["smoke-test<br/>compose up + smoke-test.sh<br/>（僅 → staging / main）"]
    pr --> flow["promotion-flow<br/>dev → staging → main"]
```

| 目標分支 | 必要檢查 |
|---|---|
| `dev` | Build + unit/architecture tests、Integration tests、Docker images build |
| `staging` | 上述三項 + Smoke test (docker compose) + Promotion flow（只接受來自 `dev`） |
| `main` | 上述三項 + Smoke test (docker compose) + Promotion flow（只接受來自 `staging`） |

## 授權

[MIT](LICENSE)

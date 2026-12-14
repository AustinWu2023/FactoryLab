# 架構

[← 回到 README](../README.md)

## 技術堆疊

| 類別 | 技術 |
|---|---|
| 執行環境 | .NET 10（C#）、ASP.NET Core |
| API | FastEndpoints 9（REST + Swagger）、FluentValidation、SignalR |
| 前端 | Blazor Server（Interactive Server） |
| 資料庫 | PostgreSQL 17、EF Core 10（Npgsql，每個模組一個 schema，見[資料庫結構](database.md)） |
| 訊息 | RabbitMQ 4（AMQP + MQTT plugin）、RabbitMQ.Client 7、MQTTnet 5、Outbox / Inbox 模式 |
| AI 助理（選用） | Ollama（本機 LLM）、Microsoft.Extensions.AI、OllamaSharp、Markdig |
| 測試 | xUnit、Testcontainers（PostgreSQL / RabbitMQ）、NetArchTest（架構規則） |
| 部署 / CI | Docker Compose、GitHub Actions（建置、測試、映像檔、煙霧測試） |

套件的確切版本集中在 [`Directory.Packages.props`](../Directory.Packages.props)。

## 系統架構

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

## 專案相依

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
| `src/Hosts/FactoryLab.Web` | Blazor Server 管理介面（只透過 API 存取），畫面見 [README](../src/Hosts/FactoryLab.Web/README.md) |
| `src/Hosts/FactoryLab.Assistant` | 選用的設備問答助理，見 [README](../src/Hosts/FactoryLab.Assistant/README.md) |
| `src/Modules/*` | Factory / Template / Device / Scenario / Simulation / Monitoring 六個模組 |
| `src/Simulation/FactoryLab.Simulation.Core` | 純模擬引擎、產生器、狀態機、驗證器 |
| `src/Shared/*` | SharedKernel、Contracts（訊息、DTO、模組介面） |
| `src/Infrastructure/FactoryLab.Infrastructure.Messaging` | RabbitMQ.Client / MQTTnet 封裝 |
| `samples/FactoryLab.MqttSubscriber` | 外部訂閱範例（偵測重複、跳號、亂序、LWT） |
| `samples/scenarios` | 範例劇本 JSON，見 [samples/README.md](../samples/README.md) |

設計決策見 [ADR](adr/README.md)。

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

## 限制（MVP）

| 項目 | 上限 |
|---|---|
| 設備數 | 100 |
| 同時 active run | 1（DB 唯一索引保證） |
| Worker | 1 個 instance |
| 發送間隔 | ≥ 100 ms，且為 100 的倍數 |
| 單次 run 長度 | 3600 秒 |

Worker 重啟不續跑；保證為「至少一次 + 冪等處理」，不是 exactly-once。

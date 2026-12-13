# FactoryLab

**工業設備資料模擬器：在上線前，用虛擬設備和可重現的故障情境，測出 MES / IoT 接收端的問題。**

> An industrial device data simulator. Virtual CNC, PLC and sensor devices publish MQTT telemetry with scripted fault injection, so you can test how robust your MES / IoT receiver really is before going live.

## 解決什麼問題

真實產線的設備資料並不乾淨：訊息會**重複**、序號會**跳號**、到達順序會**錯亂**，設備也可能**突然斷線**。這些狀況在開發階段很難用真實機台重現，往往等到上線後，才發現接收端處理不了。

FactoryLab 用虛擬的 CNC、PLC 與感測器設備透過 MQTT 發送遙測資料，並依劇本在指定時間注入這些故障，讓接收端在上線前就能被完整測試。

## 主要功能

- **虛擬設備**：以模板建立 CNC / PLC / 感測器，每台設備都是獨立的 MQTT client
- **故障注入劇本**：重複訊息、序號缺漏、亂序、設備斷線（MQTT Last Will），相同設定可重現相同結果
- **即時監控**：Web 儀表板每秒更新設備狀態與發送計數
- **🤖 AI 設備問答**：用自然語言詢問設備與即時數值，由本機 LLM（Ollama）透過唯讀工具查詢真實資料回答

## 快速開始

```bash
cp .env.example .env        # 修改密碼
docker compose up -d --build
```

啟動後開啟 http://127.0.0.1:5081 。首次啟動會自動建立示範工廠、三台設備和示範劇本「CNC failure demo」，直接啟動模擬就能看到效果。

> 本工具僅供本機或使用者授權的測試環境使用；預設只綁定 `127.0.0.1`，且不連外部 MQTT broker（見 [ADR-0003](docs/adr/0003-messaging-topology.md)）。

## 技術堆疊

.NET 10 · ASP.NET Core（FastEndpoints）· Blazor Server · SignalR · PostgreSQL · EF Core · RabbitMQ（AMQP + MQTT）· Ollama · Docker Compose · GitHub Actions

架構採 **Modular Monolith**，以 **Outbox / Inbox 模式**確保訊息可靠傳遞，並用架構測試守住模組邊界。

## 文件

| 想了解 | 文件 |
|---|---|
| 畫面截圖 | [Web 管理介面](src/Hosts/FactoryLab.Web/README.md) |
| 系統架構、模擬流程與限制 | [docs/architecture.md](docs/architecture.md) |
| 資料庫結構（ER 圖） | [docs/database.md](docs/database.md) |
| REST API 與 MQTT 訊息格式 | [docs/api.md](docs/api.md) |
| AI 設備問答助理 | [FactoryLab.Assistant](src/Hosts/FactoryLab.Assistant/README.md) |
| 啟動、操作與故障處理 | [docs/operations.md](docs/operations.md) |
| 本機開發、測試與 CI | [docs/development.md](docs/development.md) |
| 測試紀錄（含操作錄影） | [docs/testing.md](docs/testing.md) |
| 範例劇本與外部訂閱者 | [samples/README.md](samples/README.md) |
| 設計決策（ADR） | [docs/adr](docs/adr/README.md) |
| 開發進度 | [docs/checklist.md](docs/checklist.md) |
| 回報安全性問題 | [SECURITY.md](SECURITY.md) |

## 授權

[MIT](LICENSE)

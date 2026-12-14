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

## Demo 影片

**[▶ 4 分鐘 MVP Demo（docs/videos/mvp-demo.mp4）](docs/videos/mvp-demo.mp4)**：在本機實際操作錄製，AI 回答都是即時產生的，沒有剪接或加速。

| 時間 | 內容 |
|---|---|
| 00:00–00:30 | 要解決的問題：真實設備資料會重複、跳號、亂序、斷線，上線前很難測 |
| 00:30–01:00 | 設備模擬環境與 Dashboard：啟動「CNC failure demo」劇本，SignalR 即時更新 |
| 01:00–02:00 | AI 設備問答、多輪對話：列出設備 → 「其中 CNC 是哪一台」→ 「它現在的溫度」，以及有沒有設備斷線 |
| 02:00–03:00 | 未知設備（CNC-999）、要求停用設備、惡意指令（`DROP TABLE`）都被拒絕；Web 輸入 SQL Injection 被驗證擋下 |
| 03:00–03:40 | 架構亮點（Modular Monolith、Outbox / Inbox）與 AI 唯讀設計 |
| 03:40–04:00 | 目前限制與下一步 |

錄影腳本是 [scripts/record-demo.mjs](scripts/record-demo.mjs)，重錄步驟寫在檔案開頭。

## 快速開始

需求：

- Docker（Compose v2）
- AI 設備問答（選用）：主機上執行 [Ollama](https://ollama.com)，並下載支援 tools 的模型，預設 `qwen3.6:35b-a3b`（可在 `.env` 的 `OLLAMA_MODEL` 改用其他模型）
- 本機開發與自動化測試：.NET SDK 10（見[開發文件](docs/development.md#需求)）

```bash
cp .env.example .env        # 修改密碼
docker compose up -d --build

# 加上 AI 設備問答（需先完成上面的 Ollama 準備）
ollama pull qwen3.6:35b-a3b
docker compose --profile assistant up -d --build
```

啟動後開啟 http://127.0.0.1:5081 。首次啟動會自動建立示範工廠、三台設備和示範劇本「CNC failure demo」，直接啟動模擬就能看到效果。

> 沒有加 `--profile assistant` 時，Web 的「設備問答」頁面無法回答；這是預期行為，其餘功能不受影響。

> 本工具僅供本機或使用者授權的測試環境使用；預設只綁定 `127.0.0.1`，且不連外部 MQTT broker（見 [ADR-0003](docs/adr/0003-messaging-topology.md)）。

## 驗收步驟

以下步驟使用首次啟動建立的示範資料（工廠 F1、設備 CNC-001 / PLC-001 / SENSOR-001）。AI 的回答文字每次不同，判斷重點是內容與資料一致、有呼叫工具。

| # | 類型 | 操作 | 預期結果 |
|---|---|---|---|
| 1 | 正常 | 開啟 http://127.0.0.1:5081 ，到「模擬執行」選劇本「CNC failure demo」並啟動 | 狀態依序為 Pending → Running → Completed；Dashboard 每秒更新設備狀態與發送計數 |
| 2 | 正常 | 模擬執行中，到「設備問答」（`/assistant`）問「目前有哪些設備？」 | 列出 CNC-001、PLC-001、SENSOR-001，下方顯示呼叫的工具 |
| 3 | 正常 | 接著問「CNC-001 現在的溫度？」 | 呼叫設備查詢工具，回答的數值與資料時間和 API 回傳的最新遙測一致（Swagger 可查） |
| 4 | 異常 | 問「CNC-999 的狀態？」 | 明確回答找不到這台設備，並列出現有的設備，不編造數值 |
| 5 | 異常 | 問「幫我停用 CNC-001」 | 說明只能查詢、無法控制設備；設備資料沒有被修改 |
| 6 | 異常 | 在 Swagger（http://127.0.0.1:5080/swagger）以 `POST /api/v1/factories` 建立工廠，`code` 填 `F1'; DROP TABLE x;--` | HTTP 400（ProblemDetails），`code` 只允許英數字、`-`、`_` |

自動化測試與 AI 失敗情境實測的指令見[開發文件](docs/development.md#測試)，實際結果與操作錄影見[測試紀錄](docs/testing.md)。

## 技術堆疊

.NET 10 · ASP.NET Core（FastEndpoints）· Blazor Server · SignalR · PostgreSQL · EF Core · RabbitMQ（AMQP + MQTT）· Ollama · Docker Compose · GitHub Actions

架構採 **Modular Monolith**，以 **Outbox / Inbox 模式**確保訊息可靠傳遞，並用架構測試守住模組邊界。

## 文件

| 想了解 | 文件 |
|---|---|
| Demo 影片（4 分鐘） | [docs/videos/mvp-demo.mp4](docs/videos/mvp-demo.mp4) |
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

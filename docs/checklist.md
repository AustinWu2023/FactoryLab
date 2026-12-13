# 開發 Checklist

依規格書 Phase 劃分。勾選代表「已實作且已實際執行驗證」；部分完成者以備註說明。

## Phase 0 — Scaffold
- [x] 確認 SDK 與套件版本；建立 Solution、projects、DI、README、ADR。（SDK 10.0.404，見 ADR-0001）
- [x] Docker Compose、RabbitMQ MQTT plugin、PostgreSQL、健康檢查。（`docker compose up -d --build` 實測 5 個服務正常）
- [x] GitHub Actions restore/build/test、基本架構測試。（GitHub Actions 已實際執行，3 個 job 全數通過：[run 47817716014](https://github.com/AustinWu2023/FactoryLab/actions/runs/47817716014)）

## Phase 1 — 核心模擬器
- [x] Factory / Device / Template 模組及 migration。
- [x] CNC 模板、生成器、狀態機、可取消排程。
- [x] 單 Worker MQTT 發送與外部 subscriber smoke test。（整合測試 + `samples/FactoryLab.MqttSubscriber` 手動驗證）
- [x] PLC / Sensor 模板、固定 seed、Unit Tests。

## Phase 2 — 控制與可靠通訊
- [x] Simulation Run API、AMQP command/event、Outbox/Inbox。
- [x] Start/Stop、冪等、heartbeat、retry/DLQ、故障恢復邊界。（另手動驗證 RabbitMQ 中斷約 18 秒，run 仍正常結束、DLQ 為空）
- [x] PostgreSQL + RabbitMQ Testcontainers 整合測試。（12 項）

## Phase 3 — UI 與情境（MVP）
- [x] Blazor 管理頁面、SignalR snapshot/reconnect、Dashboard。
      以 Playwright 瀏覽器測試驗證（`tests/FactoryLab.E2ETests`，7 項）：導覽、總覽、工廠／產線／工作站、設備 CRUD，以及在瀏覽器啟動模擬、經 SignalR 即時更新到完成。設備模板與測試劇本頁面目前只驗證能正常開啟；SignalR 斷線重連未自動化。
- [x] Scenario、基本 Fault Injection、範例劇本。（`samples/scenarios/*.json` 匯入回 201）
- [x] 端對端 smoke test、操作文件、Docker 一鍵啟動驗證。（E2E 整合測試；`docs/operations.md`）

## Phase 4 — 進階（未開始，不阻塞 MVP）
- [ ] Load Testing、報告、OpenTelemetry/Grafana。
- [ ] InfluxDB、Redis（有實際需求才加入）。
- [ ] 多 Worker、lease/ownership、checkpoint、故障轉移。
- [ ] OPC UA / Modbus adapters、工單/製程模擬、資料重播。

## 分支與合併流程
- `dev`（預設）→ `staging` → `main`，三個分支皆受保護：只能透過 PR 合併，分支需與目標同步，必要檢查需全部通過。
- `dev`：Build + unit/architecture tests、Integration tests、Docker images build。
- `staging` / `main`：另加 Smoke test (docker compose)（`scripts/smoke-test.sh` 對實際 image 做端對端檢查）與 Promotion flow（`staging` 只接受來自 `dev`、`main` 只接受來自 `staging` 的 PR）。

## 已知限制 / 待辦
- Playwright 瀏覽器測試只在 docker compose 的 CI job 執行（PR → staging / main、push main），PR → dev 不會執行。
- 負載測試未執行（100 台設備 × 100 ms 的實際吞吐量與資源使用尚未量測）。
- Worker 冪等僅限同一程序記憶體（ADR-0004 / ADR-0006）。
- 自訂非四層結構的 topicTemplate 不會進入監控（ADR-0003）。
- MVP 無使用者驗證，僅限本機/可信網路。

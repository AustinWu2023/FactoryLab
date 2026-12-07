# ADR-0008：資料庫初始化流程與監控資料

- 狀態：已採用（2026-12-07）

## Migration
- API 啟動時（`Database:MigrateOnStartup=true`）執行**單一初始化流程**：先取得 PostgreSQL advisory lock，再依模組順序套用各 DbContext migration，最後（`Database:SeedDemoData`）冪等寫入示範資料。多個 API instance 同時啟動也只會序列化執行（整合測試以兩個並行初始化驗證）。
- `dotnet FactoryLab.Api.dll --migrate-only` 只做初始化即結束，可作為獨立 migration job。
- 首次 migrate 時 EF 會記錄一則查詢 `__ef_migrations_history` 失敗的 `fail` 日誌（資料表尚不存在），屬 EF 正常行為。

## 示範資料
工廠 F1 / 產線 L1 / 工作站 S1–S3、內建模板 CNC/PLC/SENSOR（v1）、設備 CNC-001/PLC-001/SENSOR-001、劇本「CNC failure demo」。固定 ID 定義於 `Contracts.Modules.DemoIds`。

## 監控
- `MonitoringStore`（記憶體）保存每台設備最新狀態；同一 run 只接受較新的 sequence（重複、亂序不會倒退），上限 10,000 個 key。
- `MonitoringFlusher` 每秒把變更寫入 `monitoring.device_snapshots` 並**一次**推送 SignalR（不逐筆推送）。重啟時從 DB 載回。
- Web 端重連後先以 HTTP 取 snapshot，再只套用 sequence 較新的推送。
- 不做時序資料庫（InfluxDB 屬 Phase 4，有實際需求才加入）。

# 資料庫結構（ER Diagram）

[← 回到 README](../README.md)

FactoryLab 使用單一 PostgreSQL 資料庫，**每個模組有自己的 schema**，共 6 個 schema、15 張資料表。這份文件用 ER 圖說明資料表、欄位與彼此的關聯。

本文的欄位、型別、主鍵、外鍵與索引，都是從執行中的資料庫（`information_schema`、`pg_constraint`、`pg_indexes`）讀出來的，對應的程式版本是 `dev` @ `133e268`。

## 設計原則

- **一個模組一個 schema**：各自擁有 DbContext 與 migration 紀錄表（`<schema>.__ef_migrations_history`），見 [ADR-0002](adr/0002-modular-monolith-boundaries.md)。
- **跨模組不建外鍵**：模組之間只用 ID 或編號互相參照，由應用層透過 Contracts 驗證；模組內部才使用外鍵、唯一索引與交易。
- **命名**：資料表與欄位一律使用 snake_case（EF Core `UseSnakeCaseNamingConvention`）。
- **時間**：一律使用 `timestamptz`。
- **列舉值以字串儲存**：例如設備類型存成 `Cnc`，而不是 `0`。適用於 `devices.type`、`templates.device_type`、`scenario_steps.action`、`simulation_runs.status`。
- **彈性結構用 JSONB**：模板欄位定義、模擬設定快照、訊息內容、最新遙測值。

## 圖例

| 符號 | 意義 |
|---|---|
| 實線 | 資料庫中有外鍵（FK） |
| 虛線 | 邏輯關聯：沒有外鍵，由應用層維護 |
| `PK` / `FK` / `UK` | 主鍵／外鍵／唯一索引 |
| `→ 資料表` | 這個欄位參照另一張表，但沒有外鍵 |
| `\|\|` 與 `o{` 等線端符號 | 一對多、一對一等數量關係（Crow's foot 表示法） |
| 顏色 | 藍：factory、紫：template、綠：device、黃：scenario、紅：simulation、淺藍：monitoring |

## 核心資料表

先看主要的資料怎麼串起來：工廠 → 產線 → 工作站 → 設備，設備依模板版本建立；模擬執行依劇本對多台設備發送資料，監控保存每台設備最近一次的狀態。這張圖只列 8 張核心資料表，不列欄位；Outbox／Inbox、`device_configs`、`templates`、`scenario_steps` 等其他資料表見下方的總覽。

![核心資料表 ER 圖](images/database/er-core.png)

## 總覽

只列出主鍵與關聯欄位，完整欄位見後面兩張圖。

![資料庫總覽 ER 圖](images/database/er-overview.png)

| Schema | 模組 | 資料表 | 內容 |
|---|---|---|---|
| `factory` | Factory | `factories`、`production_lines`、`stations` | 工廠 → 產線 → 工作站三層階層 |
| `template` | Template | `templates`、`template_versions` | 設備模板與不可變的版本 |
| `device` | Device | `devices`、`device_configs` | 設備與其發送設定 |
| `scenario` | Scenario | `scenarios`、`scenario_steps` | 測試劇本與故障注入步驟 |
| `simulation` | Simulation | `simulation_runs`、`outbox_messages`、`inbox_messages` | 模擬執行紀錄，以及可靠傳訊用的 Outbox／Inbox |
| `monitoring` | Monitoring | `device_snapshots` | 每台設備最近一次收到的遙測 |

### 跨模組的邏輯關聯

這些關聯在資料庫中**沒有外鍵**，刪除或修改時不會由資料庫自動檢查：

| 欄位 | 參照 | 說明 |
|---|---|---|
| `device.devices.factory_id`、`line_id`、`station_id` | `factory` 的三張表 | 設備所在位置。三層都存下來，方便查詢與建立唯一索引 |
| `device.devices.template_version_id` | `template.template_versions.id` | 指向特定版本，模板修改後不影響既有設備 |
| `scenario.scenario_steps.device_code` | `device.devices.code` | **以設備編號參照**，不是 ID |
| `simulation.simulation_runs.scenario_id` | `scenario.scenarios.id` | 可為空：不使用劇本的模擬 |
| `simulation.simulation_runs.device_ids` | `device.devices.id` | `uuid[]` 陣列，一次執行包含多台設備 |
| `simulation.outbox_messages.run_id` | `simulation.simulation_runs.id` | 同一個 schema，但也沒有建外鍵 |
| `monitoring.device_snapshots.run_id` | `simulation.simulation_runs.id` | 存成**不含連字號的字串**（例如 `8f5d4132bb8e4772…`），來自 MQTT 訊息 |
| `monitoring.device_snapshots.device_code`、`factory_code`、`line_code` | 設備、工廠、產線的編號 | 從 MQTT topic 解析而來 |

## 設定資料：工廠、模板、設備

![設定資料 ER 圖](images/database/er-configuration.png)

| 資料表 | 用途 | 唯一性與刪除行為 |
|---|---|---|
| `factory.factories` | 工廠 | `code` 唯一 |
| `factory.production_lines` | 產線 | 同一工廠內 `code` 唯一；工廠底下還有產線時不能刪除（`RESTRICT`） |
| `factory.stations` | 工作站 | 同一產線內 `code` 唯一；產線底下還有工作站時不能刪除（`RESTRICT`） |
| `template.templates` | 設備模板（CNC、PLC、Sensor 各有內建模板） | `code` 唯一 |
| `template.template_versions` | 模板版本，`fields_json` 定義每個遙測欄位的範圍、單位與數值產生方式 | 同一模板內 `version` 唯一；建立後**不可修改**，變更時新增一個版本，讓過去的模擬可以重現；刪除模板時一併刪除（`CASCADE`） |
| `device.devices` | 設備 | 同一工廠內 `code` 唯一；`station_id`、`template_version_id` 有一般索引 |
| `device.device_configs` | 設備的發送設定（間隔、MQTT topic 樣板、QoS、生產週期） | 與設備一對一，主鍵就是 `device_id`；刪除設備時一併刪除（`CASCADE`） |

## 劇本、模擬執行與監控

![劇本、模擬執行與監控 ER 圖](images/database/er-simulation.png)

| 資料表 | 用途 | 唯一性與刪除行為 |
|---|---|---|
| `scenario.scenarios` | 測試劇本：長度、亂數種子 | `name` 唯一 |
| `scenario.scenario_steps` | 劇本步驟：在第幾秒，對哪台設備做什麼（`Fault`、`Disconnect`、`SensorSpike` 等） | 同一劇本內 `order` 唯一；`device_code` 有索引；刪除劇本時一併刪除（`CASCADE`） |
| `simulation.simulation_runs` | 每一次模擬執行：狀態、設定快照、時間點與發送統計 | 見下方「重要欄位」；`created_at` 有索引供列表排序 |
| `simulation.outbox_messages` | 要送給 Worker 的指令（`StartSimulation`、`StopSimulation`），和執行紀錄在同一個交易中寫入 | `message_id` 唯一；`(dispatched_at, next_attempt_at)` 索引供發送程式找出待送訊息 |
| `simulation.inbox_messages` | 已處理過的 Worker 事件（`SimulationStarted`、`SimulationProgress` 等），避免重複處理 | 主鍵為 `(message_id, consumer)` |
| `monitoring.device_snapshots` | 每台設備**最近一次**收到的遙測，不保存歷史 | 主鍵 `device_key` 為「工廠/產線/設備」，例如 `F1/L1/CNC-001`；`run_id` 有索引 |

### 重要欄位

`simulation.simulation_runs` 有幾個欄位負責保證資料正確，修改相關程式前請先了解：

| 欄位 | 作用 |
|---|---|
| `active_slot` | 執行中為 `1`，結束後設為 `NULL`。配合唯一索引，資料庫層級保證**同一時間最多只有一個執行中的模擬**（PostgreSQL 的唯一索引允許多個 `NULL`） |
| `idempotency_key`、`request_hash` | 建立模擬時必須帶 `Idempotency-Key`。相同 key 且內容相同時回傳原本的執行；內容不同時回 409。`request_hash` 是請求內容的 SHA-256 |
| `version` | 樂觀並行控制，每次更新都會遞增，避免同時更新互相覆蓋 |
| `config_snapshot` | 送給 Worker 的完整設定（JSONB），建立後不再變動。之後修改設備或劇本，不影響已建立的執行 |
| `published`、`failed`、`dropped`、`queue_full_dropped`、`duplicated` | 發送統計，由 Worker 回報的事件更新 |

Outbox／Inbox 與冪等的完整設計，見 [ADR-0004](adr/0004-reliable-messaging.md)。

## 更新這份文件

資料表結構有變動（新增 migration）時：

1. 修改 `docs/images/database/` 底下對應的 Mermaid 原始檔（`.mmd`）。`er-core.mmd` 是 `er-overview.mmd` 的簡化版，核心資料表的關聯有變動時要一起修改。
2. 重新輸出 PNG。原始檔是標準的 Mermaid `erDiagram` 語法，可以用任何 Mermaid 工具輸出，例如 [Mermaid Live Editor](https://mermaid.live) 或 mermaid-cli。
3. 更新本文的表格，並把開頭的程式版本改成目前的 commit。

可以用下列 SQL 從資料庫取得目前的欄位、約束與索引，和圖對照：

```sql
-- 欄位
SELECT table_schema, table_name, column_name, data_type, character_maximum_length, is_nullable
FROM information_schema.columns
WHERE table_schema IN ('factory','template','device','scenario','simulation','monitoring')
ORDER BY table_schema, table_name, ordinal_position;

-- 主鍵與外鍵
SELECT n.nspname, c.relname, con.conname, pg_get_constraintdef(con.oid)
FROM pg_constraint con
JOIN pg_class c ON c.oid = con.conrelid
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname IN ('factory','template','device','scenario','simulation','monitoring');

-- 索引
SELECT schemaname, tablename, indexdef FROM pg_indexes
WHERE schemaname IN ('factory','template','device','scenario','simulation','monitoring');
```

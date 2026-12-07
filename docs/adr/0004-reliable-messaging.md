# ADR-0004：Outbox / Inbox、冪等與單一 active run

- 狀態：已採用（2026-12-07）

## 決策
- `POST /simulation-runs` 在**同一個 DB transaction**寫入 `simulation_runs`（Pending）與 `outbox_messages`（StartSimulation，內含不可變設定快照）。回 202，**不**直接標記 Running。
- `OutboxDispatcher`：`SELECT … FOR UPDATE SKIP LOCKED` 取批次，以 publisher confirms + `mandatory=true` 發布；broker 確認後才寫 `dispatched_at`；失敗則指數退避（上限 60 秒），超過 `OutboxMaxAttempts` 標記 `failed_at`，若為 StartSimulation 則將 run 設為 Failed。允許重送。
- API 事件消費：manual ACK；`inbox_messages`（messageId + consumer 為 PK）與狀態更新同一 transaction；重複訊息直接 ACK。Worker 的生命週期事件使用**決定性 messageId**（`{runId}:started|completed|stopped|failed`），重送可被去重。
- Run 狀態機：Pending → Running/Stopping/Stopped/Failed/Interrupted；Running → Stopping/Completed/Stopped/Failed/Interrupted；Stopping → Stopped/Completed/Failed/Interrupted。Terminal 狀態不可再變（遲到的 progress、重複 started 都被忽略）。若 run 已 terminal 卻收到 Started，API 會補發 Stop 指令。
- 單一 active run：`active_slot`（active 時為 1，terminal 為 NULL）加唯一索引，由資料庫保證，不依賴應用層檢查。
- `Idempotency-Key`：key 唯一索引 + 請求內容 SHA-256（deviceIds 排序後）。同 key 同內容回原 runId（202）；內容不同回 409。
- 樂觀鎖：`simulation_runs.version`（每次變更 +1）；Device 使用 PostgreSQL `xmin`。
- **不宣稱 exactly-once**：保證的是「至少一次投遞 + 冪等處理」。

## Worker 端
Worker 冪等只在同一程序記憶體內成立（active run + 最近 1000 個 runId）。跨程序可靠冪等需 Worker 自有持久化 inbox/lease（Phase 4）。

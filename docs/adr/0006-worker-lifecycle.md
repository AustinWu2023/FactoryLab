# ADR-0006：Worker 生命週期、heartbeat 與故障邊界

- 狀態：已採用（2026-12-07）

## 決策
- MVP 僅支援 **一個 Worker instance**、**一個 active run**。
- StartSimulation 內含 `expiresAt = createdAt + PendingTimeoutSeconds（60s）`。過期、快照驗證失敗、或 Worker 忙碌時，Worker 回 `SimulationFailed` 並 ACK。
- Worker 每 5 秒發 `WorkerHeartbeat`（含 activeRunId）。API `RunSupervisor`：
  - Running/Stopping 超過 `HeartbeatTimeoutSeconds`（30s）沒有 heartbeat → Interrupted；
  - Pending 超過 60 秒仍未被 Worker 啟動 → Interrupted（與指令過期同時點，避免舊指令晚到又被執行）。
- Worker 重啟**不續跑**；使用者以新 runId 重試。
- Stop 指令對未知 run 也回 `SimulationStopped`，讓 API 能收斂 Stopping；並記住該 runId，晚到的 Start 會被忽略。
- Worker 優雅關閉時會停止 active run 並等待（上限 10 秒）其 terminal 事件發出。

## 後續
多 Worker 需 ownership/lease、heartbeat、fencing token 與任務分片（Phase 4）。

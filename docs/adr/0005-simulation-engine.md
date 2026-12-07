# ADR-0005：模擬引擎、虛擬時間與可重現性

- 狀態：已採用（2026-12-07）

## 決策
- `SimulationEngine` 是純、單執行緒的決定性元件：以固定 **100 ms tick** 推進虛擬時間，`AdvanceTo(virtualMs)` 只決定推進到哪裡；值永遠不讀 wall clock。
  因此 `publishIntervalMs` 與 `cycleTimeMs` 必須是 100 的倍數（驗證器強制）。
- `SimulationRunner` 以注入的 `TimeProvider` + `PeriodicTimer` 將經過時間映射為虛擬時間；測試使用 `FakeTimeProvider`。
- 每設備獨立 `System.Random`，seed 由 run seed 與設備代號經 **FNV-1a** 推導（不使用會隨機化的 `string.GetHashCode`）；單元測試釘住黃金值（以 Python 獨立計算）。
- 相同 seed + 設定快照 + 引擎版本 + tick 序列 ⇒ 相同輸出（單元測試以不同切分方式推進仍得到相同序列化結果）。不保證真實網路到達順序。
- 產生器：Constant、Random、Increment、Linear、Sine、Enum、StateDriven，另新增 **ProductionCount**（讀取加工計數器，讓 `partCount` 也是資料驅動而非寫死）。
- 加工狀態與連線狀態分離：Running 時依 `cycleTimeMs/partsPerCycle` 計數；Idle/Alarm/Maintenance/Completed 不計數；離線期間**仍計數**但不產生 telemetry（序號保持連續，接收端以 LWT/status 得知離線）。
- 劇本 `Reset` = Reset 後自動 Start（復歸並恢復生產）；`Maintain` 會先 Pause；`Finish` 結束保養並恢復生產。
- 每設備 monotonic `sequence`，`messageId = {runId}:{deviceCode}:{sequence}`；不同 run 以 runId 區隔。
- 發布端：每設備固定分配到一個 shard（保持單設備順序），每個 shard 一個有界 `Channel`；滿了採**丟棄最新並計數**（`queueFullDropped`）。連線數以 `SemaphoreSlim` 限制並發；斷線時不緩衝，發布失敗計入 `failed`，每 5 秒重試連線。

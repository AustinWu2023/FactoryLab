# ADR-0007：異常注入語意

- 狀態：已採用（2026-12-07）

| 動作 | 語意 |
|---|---|
| CounterReset | `partCount` 歸零，發 production（`reset: true`）；生產持續 |
| Disconnect | 在應用層「突然」斷線（不送 DISCONNECT）→ broker 發布 Last Will；`durationSeconds` 後重連並發 retained status |
| DuplicateMessage | 下一筆 telemetry 以相同 messageId/sequence 重送 |
| DropMessages | 接下來 `count` 筆 telemetry 產生但不送出（序號跳號，可被偵測） |
| OutOfOrder | 接下來 `count`（2–20）筆 telemetry 以有界緩衝反序送出 |
| SensorSpike | `field` 加上 `magnitude`（在 clamp 之後套用，刻意超出範圍）持續 `durationSeconds` |
| Fault / Reset / Maintain / Finish | 驅動狀態機（Fault 另發 alarm） |

- 驗證：時間範圍、目標設備存在、同設備 Disconnect 區間不可重疊、同秒同設備的 Drop/Duplicate/OutOfOrder 互斥、離線期間不可 OutOfOrder。
- 同一秒的步驟依宣告順序執行；引擎保留 `StepLog`（預期步驟 vs. 是否實際套用與原因），Worker 於 run 結束時記錄於日誌。
- MQTT 3.1.1 的 Last Will 以「不送 DISCONNECT 直接關閉 socket」觸發；MQTT 5 使用 `DisconnectWithWillMessage`。已以整合測試驗證 LWT 會送達、正常斷線不會送達。
- 這是**應用層模擬**，不等於真實網路故障；真實網路故障（延遲、封包遺失）後續以 Toxiproxy 處理。
- 僅用於使用者授權的測試環境；預設不連外部正式系統（見 ADR-0003 allowlist）。

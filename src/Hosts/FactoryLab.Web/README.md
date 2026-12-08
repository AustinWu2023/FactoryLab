# FactoryLab.Web：管理介面

[← 回到 README](../../../README.md)

Blazor Server（Interactive Server）管理介面，只透過 API 存取資料，即時數值經 SignalR 每秒更新。啟動後開啟 http://127.0.0.1:5081 ，操作流程見[操作手冊](../../../docs/operations.md#2-典型流程web)。

## 畫面

總覽：Worker 狀態、目前執行進度與各設備即時數值。

![總覽 Dashboard](../../../docs/images/dashboard.png)

執行詳情：發送計數、劇本注入的故障，以及設備斷線（MQTT Last Will）即時反映。

![模擬執行詳情](../../../docs/images/run-detail.png)

設備問答（選用）：見 [FactoryLab.Assistant](../FactoryLab.Assistant/README.md)。

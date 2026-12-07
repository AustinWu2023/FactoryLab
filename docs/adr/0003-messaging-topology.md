# ADR-0003：MQTT / AMQP 分工與 RabbitMQ 拓撲

- 狀態：已採用（2026-12-07）

## 決策
- **MQTT（設備資料面）**：Worker 每台虛擬設備一個 MQTTnet client（預設 MQTT 3.1.1，可設 5.0），QoS 0/1；QoS 2 在 API 與驗證器明確拒絕（RabbitMQ 不支援）。
- **Topic**：`{topicTemplate}/{kind}`，預設 `factory/{factoryId}/{lineId}/{deviceId}/{telemetry|status|alarm|heartbeat|production}`。
  佔位符代入的是 **代號**（例如 `F1/L1/CNC-001`）而非 GUID，便於人工訂閱；所有代號限制為 `[A-Za-z0-9_-]{1,64}`，禁止 `/ . + #`，確保 MQTT `/` ⇄ AMQP `.` 映射無歧義。
- telemetry 不 retain；status retain；Last Will 寫入 status topic（retain）。
- **AMQP（控制面）**：`factorylab.commands`（direct）→ `factorylab.worker.commands`；`factorylab.events`（topic）→ `factorylab.api.events`（`simulation.*`、`worker.heartbeat`）。
  兩者皆為 quorum queue，`x-delivery-limit=5`，超過即 dead-letter 至 `factorylab.dlx` → `*.dlq`（有界 retry，不無限 requeue）。
- **監控**：`factorylab.api.monitoring`（classic）綁定 `amq.topic` 的 `factory.*.*.*.telemetry|status|alarm`，`x-max-length=10000` + `drop-head`，避免慢消費者造成 broker 記憶體無界成長。
- 拓撲由 API 與 Worker 啟動時冪等宣告（`AmqpTopologyInitializer`）。
- 外部 MQTT broker 預設停用：`Mqtt:ExternalBrokerEnabled=false` 時 host 必須在 allowlist（預設 localhost/127.0.0.1/rabbitmq）。外部 broker 若無 AMQP 橋接，設 `Mqtt:BrokerSupportsAmqpBridge=false`，API 不建立監控消費者（標示不支援，而非假裝等價）。

## 已知限制
自訂 topicTemplate 若不是 `factory/x/y/z` 四層結構，監控 queue 不會收到（仍會發布給外部訂閱者）。

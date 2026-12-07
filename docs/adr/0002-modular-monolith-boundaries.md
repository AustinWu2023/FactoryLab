# ADR-0002：Modular Monolith 模組邊界

- 狀態：已採用（2026-12-07）

## 決策
- 6 個模組各一個 csproj（Factory / Device / Template / Scenario / Simulation / Monitoring），內部以 `Domain`、`Features`（Vertical Slice：FastEndpoints endpoint + validator）、`Infrastructure` 分資料夾。
- 跨模組只透過 `FactoryLab.Contracts` 的公開介面（`IDeviceQueries`、`IFactoryHierarchyQueries`、`ITemplateQueries`、`IScenarioQueries`、`ISimulationRunQueries`、`IRunStatusNotifier`）在同程序呼叫；不使用 HTTP/gRPC/RabbitMQ 模擬內部呼叫。
- DbContext、Entity、Endpoint 皆 `internal`；HTTP DTO 放在 `Contracts.Api`（Web 與 API 共用，不含 EF 型別）。
- 單一 PostgreSQL；每個模組一個 schema、一個 DbContext、一個 `__ef_migrations_history`（位於自身 schema）。跨模組 ID 不建 FK，於應用層透過 Contracts 驗證；模組內使用 FK、唯一索引與交易。
- API 是 composition root（`AddXxxModule`）。`FactoryLab.Simulation.Core` 是純函式庫（無 EF/RabbitMQ/MQTT/ASP.NET 依賴），API 模組與 Worker 共用其驗證器與引擎。
- `FactoryLab.ArchitectureTests` 以 NetArchTest + 反射強制：模組互不引用、Domain 不依賴 Infrastructure/EF、DbContext 不公開、Core 純淨、Worker 不引用模組/EF/Npgsql、專案圖無循環；並有正向對照測試避免規則形同虛設。

## 取捨
Device 模組儲存 `factoryId/lineId`（建立時由 Factory 模組解析），換取「同工廠設備代號唯一」可用 DB 唯一索引保證。工作站不提供搬移，避免失同步。

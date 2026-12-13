# 開發、測試與 CI

[← 回到 README](../README.md)

## 需求

- .NET SDK 10.0.404（`global.json` 鎖定）
- Docker（Compose v2）— 一鍵啟動與整合測試需要

## 本機開發

```bash
docker compose up -d postgres rabbitmq
dotnet run --project src/Hosts/FactoryLab.Api
dotnet run --project src/Hosts/FactoryLab.Simulation.Worker
dotnet run --project src/Hosts/FactoryLab.Web
dotnet run --project src/Hosts/FactoryLab.Assistant   # 選用，需要 Ollama，見 Assistant 的 README
```

連線字串與帳密以環境變數或 user-secrets 覆寫（`ConnectionStrings__Postgres`、`RabbitMq__Password`、`Mqtt__Password` 等）。

## 測試

```bash
dotnet test tests/FactoryLab.UnitTests          # 快速
dotnet test tests/FactoryLab.ArchitectureTests  # 快速
dotnet test tests/FactoryLab.IntegrationTests   # 需要 Docker（Testcontainers）
scripts/smoke-test.sh                           # 對已啟動的 docker compose stack 做煙霧測試（需 curl、jq）
```

需要實際用瀏覽器操作的驗證，結果與操作錄影記錄在[測試紀錄](testing.md)。

煙霧測試會檢查 API ready、Web、Worker heartbeat、demo 設備，並啟動一個 10 秒的模擬，確認它 `Completed`、有發送訊息且資料經 MQTT 進到監控。可傳入其他位址：`scripts/smoke-test.sh http://127.0.0.1:5080 http://127.0.0.1:5081`。

## CI 與分支流程

CI（`.github/workflows/ci.yml`）不執行負載測試。PR 一律觸發；push 只在 `main` 觸發；同一個 PR 有新 commit 時會取消舊的 run：

```mermaid
flowchart LR
    pr(["PR / push main"]) --> fast["build-and-fast-tests<br/>Unit + Architecture"]
    fast --> integ["integration-tests<br/>Testcontainers"]
    fast --> img["docker-images<br/>compose build"]
    fast --> smoke["smoke-test<br/>compose up + smoke-test.sh<br/>（僅 → staging / main）"]
    pr --> flow["promotion-flow<br/>dev → staging → main"]
```

| 目標分支 | 必要檢查 |
|---|---|
| `dev` | Build + unit/architecture tests、Integration tests、Docker images build |
| `staging` | 上述三項 + Smoke test (docker compose) + Promotion flow（只接受來自 `dev`） |
| `main` | 上述三項 + Smoke test (docker compose) + Promotion flow（只接受來自 `staging`） |

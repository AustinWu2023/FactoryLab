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

## 資安掃描

資安掃描放在獨立的 workflow（`.github/workflows/security.yml`）。PR 和 push 到 `main` 時執行，另外每週一 09:23（台灣時間）會在 `dev` 上自動重跑一次，抓出程式合併之後才公布的漏洞。

| 檢查 | 內容 | 發現問題時 |
|---|---|---|
| CodeQL (csharp) | C# 程式碼的安全性問題（`security-extended` 規則集），例如 SQL injection、路徑穿越、不安全的反序列化 | 結果顯示在 PR 與 Security 分頁 |
| CodeQL (actions) | workflow 檔本身的問題，例如指令注入、權限過大 | 同上 |
| Dependency review | PR 新增或升級的套件是否有已知漏洞（任何嚴重度） | **PR 檢查失敗** |
| NuGet 稽核（NuGetAudit） | 每次 `dotnet restore` 都會檢查所有 NuGet 套件（含間接相依）。設定在 `Directory.Build.props` | **restore 失敗**，本機與 CI 都一樣 |
| Image scan（Trivy） | api、worker、web、assistant、rabbitmq、postgres 六個映像中，已有修補版本的 HIGH／CRITICAL 漏洞 | **只回報**：結果在 Security 分頁和 job 摘要，CI 不會失敗 |

映像掃描只回報，是因為大部分漏洞來自第三方基底映像（Ubuntu、Alpine、PostgreSQL、RabbitMQ），要等原作者重建映像才會修好，我們無法自行處理。我們能處理的部分（例如把 .NET runtime 升到新的修補版本），由 Dependabot 開 PR 提醒。

[Dependabot](../.github/dependabot.yml) 每週一檢查 NuGet 套件、GitHub Actions、Dockerfile 基底映像與 `docker-compose.yml` 的映像，有新版本時開 PR 到 `dev`。同一類的小版本更新會合併成一個 PR。

儲存庫設定中另外已開啟 Secret scanning 與推送保護（push protection），含金鑰或密碼的 commit 會在 push 時被擋下。

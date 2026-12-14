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
FACTORYLAB_E2E_WEB_URL=http://127.0.0.1:5081 \
  dotnet test tests/FactoryLab.E2ETests         # 瀏覽器測試（Playwright），對已啟動的 stack 執行
python3 scripts/assistant-eval.py               # AI 助理失敗情境實測（需 --profile assistant 與 Ollama）
```

需要實際用瀏覽器操作的驗證，結果與操作錄影記錄在[測試紀錄](testing.md)。

AI 助理實測會對執行中的 Assistant 問一組失敗情境（查無資料、未知設備、要求控制設備、用簡體提問、無關問題等），每題重複數次（預設 3 次，`--rounds` 調整），檢查回答內容、是否呼叫工具、有沒有簡體字，並比對提問前後的 API 資料確認沒有被修改。加上 `--json out.json` 保存每次回答；修改判斷條件後可用 `--rejudge out.json` 重新判定，不必再問一次模型。模型的回答不固定，所以不放進 CI；結果記錄在[測試紀錄](testing.md#2026-12-13ai-助理失敗情境實測)。

煙霧測試會檢查 API ready、Web、Worker heartbeat、demo 設備，並啟動一個 10 秒的模擬，確認它 `Completed`、有發送訊息且資料經 MQTT 進到監控。可傳入其他位址：`scripts/smoke-test.sh http://127.0.0.1:5080 http://127.0.0.1:5081`。

### 瀏覽器測試（Playwright）

`tests/FactoryLab.E2ETests` 用 [Playwright for .NET](https://playwright.dev/dotnet/) 控制 Chromium，像使用者一樣操作 Blazor 頁面。測試不會自己啟動服務，而是對已經啟動的 stack（docker compose）執行；沒有設定 `FACTORYLAB_E2E_WEB_URL` 時，所有測試都會標示為略過，所以單純執行 `dotnet test` 不受影響。

第一次執行前，要先建置專案並安裝 Chromium：

```bash
docker compose up -d --build --wait
dotnet build tests/FactoryLab.E2ETests
pwsh tests/FactoryLab.E2ETests/bin/Debug/net10.0/playwright.ps1 install chromium
FACTORYLAB_E2E_WEB_URL=http://127.0.0.1:5081 dotnet test tests/FactoryLab.E2ETests
```

| 環境變數 | 用途 | 預設值 |
|---|---|---|
| `FACTORYLAB_E2E_WEB_URL` | Web 的網址；沒有設定時略過全部測試 | （無） |
| `FACTORYLAB_E2E_API_URL` | API 的網址，只用來準備與清除測試資料 | `http://127.0.0.1:5080` |
| `FACTORYLAB_E2E_HEADED` | 設為 `1` 會顯示瀏覽器視窗，方便觀察 | 不顯示 |
| `FACTORYLAB_E2E_ARTIFACTS` | 測試失敗時，截圖與 Playwright trace 的存放位置 | 測試輸出目錄下的 `e2e-artifacts` |
| `FACTORYLAB_E2E_SLOWMO` | 每個瀏覽器操作放慢的毫秒數，方便觀察或錄影 | 不放慢 |
| `FACTORYLAB_E2E_VIDEO` | 設定後，每項測試都會錄成 `{類別}.{測試}.webm` 存到這個目錄（範例見[測試紀錄](testing.md#重新錄影)） | 不錄影 |

| 測試 | 驗證內容 |
|---|---|
| `NavigationTests` | 側邊欄每個連結都能開啟對應頁面（標題、網址、分頁標題、目前選取的項目）；總覽顯示 Worker 上線；不存在的網址顯示「找不到頁面」 |
| `FactoryTests` | 建立工廠 → 產線 → 工作站，再由下往上以兩段式確認刪除；`code` 欄位不合法時顯示驗證錯誤 |
| `DeviceTests` | 新增設備（依類型篩選模板）、搜尋、編輯、刪除 |
| `SimulationRunTests` | 在瀏覽器啟動 6 秒的模擬：SignalR 顯示已連線、設備的即時資料出現、執行結束後頁面自動變成「已完成」，並出現在執行紀錄中 |

- 每個測試結束後，也會檢查 Blazor 沒有出現未處理錯誤的提示列，頁面也沒有 JavaScript 錯誤。
- 測試建立的工廠與設備，`code` 都以 `E2E-` 開頭，測試結束時（即使失敗）會透過 API 清除。
- 測試共用同一套 stack，而模擬同時只能有一個執行，所以測試依序執行，不平行。
- 測試失敗時會留下截圖與 trace，可用 `pwsh tests/FactoryLab.E2ETests/bin/Debug/net10.0/playwright.ps1 show-trace <trace.zip>` 逐步查看當時的畫面與操作。

## CI 與分支流程

CI（`.github/workflows/ci.yml`）不執行負載測試。PR 一律觸發；push 只在 `main` 觸發；同一個 PR 有新 commit 時會取消舊的 run：

```mermaid
flowchart LR
    pr(["PR / push main"]) --> fast["build-and-fast-tests<br/>Unit + Architecture"]
    fast --> integ["integration-tests<br/>Testcontainers"]
    fast --> img["docker-images<br/>compose build"]
    fast --> smoke["smoke-test<br/>compose up + smoke-test.sh<br/>+ Playwright 瀏覽器測試<br/>（僅 → staging / main）"]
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

### 資安相關測試

除了上面的掃描，下列測試會隨一般 CI 執行，失敗時 PR 檢查就會失敗：

| 測試 | 位置 | 驗證內容 |
|---|---|---|
| 禁用 Raw SQL | `ArchitectureTests/RawSqlTests.cs` | 程式中不得使用 `FromSqlRaw`、`ExecuteSqlRaw` 等字串 SQL API；直接使用 ADO.NET 指令只允許資料庫初始化一處 |
| SQL Injection | `IntegrationTests/SqlInjectionTests.cs` | 對真實 PostgreSQL 送出 12 種惡意字串（`DROP TABLE`、`' OR '1'='1`、`pg_sleep` 等）：寫進名稱欄位時原樣存入與讀回，資料表與資料筆數不變；放進 `code`、查詢參數或路由時，在執行任何查詢前就被拒絕（400／404） |
| MQTT broker 允許清單 | `UnitTests/Messaging/MqttHostAllowlistTests.cs` | 預設只能連到 `localhost`、`127.0.0.1`、`rabbitmq`，必須完全相符（不接受前綴、後綴或前後空白）；自訂 `Mqtt__AllowedHosts` 會取代預設清單；不在清單中的主機會讓 Worker 在建立任何網路連線前就啟動失敗 |

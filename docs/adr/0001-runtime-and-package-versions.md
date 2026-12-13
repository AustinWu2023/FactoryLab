# ADR-0001：Runtime 與套件版本鎖定

- 狀態：已採用（2026-12-07）

## 背景
規格要求 .NET 10，且套件版本需「實際驗證過」才可鎖定。開發機預設 PATH 上的 `dotnet` 是 SDK 8，.NET 10 SDK（10.0.404）安裝在 `~/.dotnet`；另外機器上有私有 NuGet 來源。

## 決策
- `global.json` 鎖定 SDK `10.0.404`（`rollForward: latestFeature`），所有專案 `net10.0`。
- 使用 Central Package Management（`Directory.Packages.props`），版本皆經 `dotnet restore/build/test` 實測：
  FastEndpoints 9.0.0、EF Core 10.0.16、Npgsql EF 10.0.4、EFCore.NamingConventions 10.0.1、MQTTnet 5.2.0.1603、
  RabbitMQ.Client 7.3.0、Testcontainers 4.17.0、xUnit 2.9.3、NetArchTest 1.3.2。
- 專案內 `nuget.config` 只保留 nuget.org（`<clear/>`），避免私有來源影響可重現建置與 CI。
- Docker 映像固定版本：`rabbitmq:4.4.1-management`、`postgres:17.12-alpine`、`dotnet/sdk:10.0.404`、`dotnet/aspnet|runtime:10.0.16`。
- 測試框架採 xUnit v2（2.9.3）：本機 SDK 未附 xUnit v3 範本，v2 穩定且足夠；未來可升級。
- `TreatWarningsAsErrors=true`。

## 影響
升級任何套件需重新跑完整測試並更新本 ADR。EF Core 11 / Npgsql 11 需要 .NET 11，不可直接升級。

## 更新紀錄
- 2026-12-13：RabbitMQ 由 4.3.8 升到 4.4.1（Dependabot PR #31），以 docker compose 煙霧測試與整合測試驗證 MQTT 流程。
- 2026-12-13：runtime 映像 `dotnet/aspnet|runtime` 由 10.0.15 升到 10.0.16（PR #33），修正映像掃描（Trivy）發現的 .NET runtime 與 ASP.NET Core 高風險漏洞。SDK（10.0.404，只用於建置階段）與 NuGet 套件版本不變。
- 2026-12-13：NuGet 小版本與修補版本更新（Dependabot PR #34）：ASP.NET Core、EF Core 與 Hosting／Logging／Options 相關套件由 10.0.15 升到 10.0.16，`Microsoft.Extensions.AI` 由 11.0.1 升到 11.1.0，測試相關套件升修補版本；`dotnet-ef` 工具同步升到 10.0.16。以單元、架構、整合測試、docker compose 煙霧測試與 Assistant 實際問答驗證。
- 2026-12-13：新增 `Microsoft.Playwright` 1.66.0（Chromium headless shell v1259），用於 Blazor UI 的瀏覽器測試（`tests/FactoryLab.E2ETests`），只在測試專案使用。
- 2026-12-13：Assistant 內嵌 OpenCC（Apache-2.0）的簡繁字表（`STCharacters.txt`、`TWVariants.txt` 整理成 `Resources/simplified-to-taiwan.txt`），用來擋掉回答中的簡體字。只使用資料檔，不新增 NuGet 套件；授權聲明見 `THIRD-PARTY-NOTICES.md`。

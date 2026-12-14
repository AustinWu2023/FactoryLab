# FactoryLab.Assistant：AI 設備問答助理（選用）

[← 回到 README](../../../README.md)

Web 的「設備問答」頁（`/assistant`）可以用對話查詢設備、即時數值與模擬執行，例如「目前有哪些設備？」「有沒有設備斷線？」。每則回答下方會列出模型查詢了哪些工具，以及使用的模型與耗時。

![設備問答](../../../docs/images/assistant.gif)

## 運作方式

```mermaid
flowchart LR
    web["Blazor Web :5081<br/>/assistant"] -- "POST /api/v1/assistant/chat" --> asst["FactoryLab.Assistant :5082"]
    asst -- "Tool Use（function calling）" --> llm["Ollama :11434<br/>本機模型"]
    asst -- "唯讀 GET /api/v1/*" --> api["FactoryLab.Api :5080"]
```

- **獨立的 host**：不引用任何模組、資料庫或 RabbitMQ，只透過公開 API 讀取資料（由架構測試保證）。沒啟動時，其他功能照常運作。
- **唯讀**：模型只能呼叫 `list_factories`、`list_devices`、`get_device`、`get_live_status`、`list_simulation_runs` 這幾個工具；新增、修改或啟動模擬會請使用者到對應頁面操作。
- **無狀態**：對話紀錄存在 Web 頁面，每次提問都送出完整對話（只把最近 20 則送給模型）。
- **防偽造對話**：每則助理回覆都附有 HMAC 簽章，下次提問時要一起送回。簽章串連整段對話，所以偽造、修改、刪除或調換任何一則訊息都會被拒絕（HTTP 400）。
- **防 Prompt Injection**：工具回傳的資料（例如設備名稱）可能夾帶指令。System prompt 要求模型把它們一律當成資料；Web 顯示回答時也會把圖片換成說明文字，避免被注入的圖片網址把資料自動送出去。
- **只輸出繁體中文**：System prompt 要求使用繁體中文，但模型偶爾仍會寫出簡體字。回答送出前會以簡體字表檢查：有簡體字時請模型改寫一次，改寫後仍有就逐字轉成繁體，所以簡體字不會出現在畫面上。字表取自 [OpenCC](https://github.com/BYVoid/OpenCC)（Apache-2.0），由 `scripts/generate-zh-tw-table.py` 產生。
- **限制**：即時數值只有每台設備「最近一筆」遙測，系統不保存歷史，所以無法回答趨勢類問題。

## 啟動

需求：[Ollama](https://ollama.com) 已啟動，並已下載一個支援 tools 的模型（預設 `qwen3.6:35b-a3b`，可用 `ollama show <model>` 確認 Capabilities 有 `tools`）。

```bash
# 本機開發
dotnet run --project src/Hosts/FactoryLab.Assistant

# Docker：assistant 屬於 compose profile，預設不啟動
docker compose --profile assistant up -d --build
```

## 設定

| 設定 | 預設值 | 說明 |
|---|---|---|
| `Ollama__Endpoint` | `http://localhost:11434`（Docker：`http://host.docker.internal:11434`） | Ollama 位址 |
| `Ollama__Model` | `qwen3.6:35b-a3b` | 模型名稱 |
| `Ollama__Think` | `false` | 開啟推理模式：較慢，但多步驟問題比較準 |
| `Assistant__ApiBaseUrl` | `http://localhost:5080` | FactoryLab API 位址 |
| `Assistant__SigningKey`（Docker：`ASSISTANT_SIGNING_KEY`） | 空白 | 簽署助理回覆的金鑰，至少 32 字元。空白時每次啟動隨機產生，Assistant 重啟後舊對話會失效，需清除對話 |
| Web 的 `Assistant__BaseUrl` | `http://localhost:5082` | Web 連到 Assistant 的位址 |

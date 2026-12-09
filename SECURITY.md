# 安全性政策

> To report a security vulnerability, please use GitHub's private vulnerability reporting instead of opening a public issue.

## 支援的版本

只有最新的版本會收到安全性修正。請先確認問題在 `main` 分支上仍然存在。

| 版本 | 支援 |
| --- | --- |
| 最新版本（`main`） | ✅ |
| 更早的版本 | ❌ |

## 回報漏洞

**請不要在公開的 Issue、Pull Request 或討論中回報安全性問題。**

請到 [Security → Report a vulnerability](https://github.com/AustinWu2023/FactoryLab/security/advisories/new) 私下回報，並盡量附上：

- 問題的類型與影響（例如未經授權的存取、注入、資料外洩、對外部 MQTT broker 的非預期連線）
- 重現的步驟、受影響的 API、劇本或元件，以及使用的版本或 commit
- 可以重現問題的最小設定或劇本（請不要附上真實產線的設備資料或連線資訊）

這是個人維護的專案，會盡快回覆並評估。確認是漏洞後，會先修正並發布，再公開說明；回報者可以選擇是否在說明中具名。

## 不在範圍內的情況

FactoryLab 是給**測試環境**使用的模擬器，以下情況屬於已知的使用限制，不視為漏洞：

- 目前**沒有使用者驗證**。服務預設只綁定 `127.0.0.1`；改成 `BIND_ADDRESS=0.0.0.0` 對外開放時，請自行加上網路隔離。
- `.env.example` 中的範例密碼（例如 `change-me-postgres`）。請勿在共用或正式環境使用範例值。
- 依設定連線到已授權的外部 MQTT broker，並依劇本送出故障資料，這是模擬器的預期行為。

其他安全注意事項請見 [docs/operations.md](docs/operations.md#7-安全注意事項)。如果發現這些限制以外的方式可以繞過防護（例如未設定 `Mqtt__ExternalBrokerEnabled` 也能連到外部 broker），就屬於漏洞，請私下回報。

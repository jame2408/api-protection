# 資安政策

**English:** Please report vulnerabilities privately through
[GitHub private vulnerability reporting](https://github.com/jame2408/api-protection/security/advisories/new).
Do not open a public issue.

## 回報漏洞

請用 [GitHub 私下回報](https://github.com/jame2408/api-protection/security/advisories/new)，**不要開公開 issue**。內容請包含：

- 受影響的檔案、端點或設定，以及 commit
- 重現步驟，或最小的概念驗證
- 攻擊者需要什麼前提，能做到什麼

請只在自己架設的環境測試（`docker compose --profile app up -d --build`），不要附上真實的金鑰、權杖或個人資料。

這是個人維護的專案，沒有承諾的回應時限，也沒有獎金。確認後會在同一則回報說明處理方式；修正公開之前，請先不要公開細節。

## 支援範圍

只有 `main` 的最新版本會收到修正，目前沒有發行版。

## 哪些算漏洞

| 算 | 不算 |
|:--|:--|
| 繞過金鑰驗證、權限範圍、IP 限制或請求簽章 | repo 內的開發與測試用機密（`appsettings.Development.json`、各 compose 檔、`perf/`、測試）：刻意公開。其中權杖簽章金鑰、pepper 與管理介面的 session 密碼，非開發環境預設拒絕使用；資料庫、RabbitMQ、Keycloak 的開發密碼**沒有**這層防護，只能用在本機 |
| 跨租戶讀寫，或以較低角色執行較高權限的操作 | 需要先取得資料庫擁有者、叢集管理者或 IdP 管理者權限的攻擊 |
| 撤銷、鎖定、登出之後仍可使用 | 沒有依[部署文件](docs/operations.md)設定造成的問題，例如把內部端點對外開放 |
| 機密出現在日誌、回應或稽核紀錄 | `samples/` 的參考 Gateway 沒有實作限流等產品功能 |
| 竄改或刪除稽核紀錄而不被擋下 | 已寫明並接受的限制（各 ADR 的 Trade-offs） |

威脅模型見 [PRD §2.2](docs/design/prd.md)，責任邊界見 [README](README.md#保護什麼不保護什麼)。

## 你是使用者，而且金鑰外洩了

那不是本專案的漏洞。請依 [SOP-09 憑證外洩處理](docs/sop/sop-09-credential-leak.md) 立即撤銷或鎖定。

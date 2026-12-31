# API 金鑰管理系統需求

這份文件列出需求編號與目前的做法。行為細節看 `.feature` 場景，理由看 [ADR](../adr/README.md)。

## 1. 系統目的

替多租戶的機器對機器通訊管理 API 金鑰：發放、驗證、輪替、撤銷，並留下稽核與異常告警。API 金鑰是持有者令牌，外洩即可冒用，所以重點是外洩後擋得快、查得到。

本系統只回答「這把金鑰現在能不能做這件事」。放行、限流與快取由使用方的 Gateway 執行。

## 2. 威脅模型

### 2.1 前提

不信任任何網路位置，假設網路隨時可能被監聽。

### 2.2 威脅與對策

| 威脅 | 情境 | 對策 |
|:--|:--|:--|
| 金鑰洩漏 | 金鑰被提交到公開儲存庫或寫進前端程式 | R-SEC-01、R-SEC-02、R-REV-01 |
| 資料庫外流 | 攻擊者拿到備份，嘗試還原金鑰 | R-SEC-03、R-STR-01、R-STR-02 |
| 竊聽與重送 | 攔截合法請求後重送 | R-SEC-04、R-SEC-05 |
| 權限提升 | 用唯讀金鑰呼叫寫入介面 | R-GOV-01、R-GOV-03 |
| 資源耗盡 | 用合法金鑰灌大量請求 | R-GOV-02、R-MON-01 |
| 計時側信道 | 由回應時間推測金鑰 | R-SEC-06、R-VAL-01 |

## 3. 需求與現況

| 編號 | 需求 | 現況 |
|:--|:--|:--|
| R-SEC-01 | 金鑰含可辨識前綴，便於掃描工具識別與撤銷 | `apk_{租戶段}_{環境}`（`ApiKeyFormat`） |
| R-SEC-02 | 支援公開儲存庫掃描整合 | 提供洩漏通報端點 `POST /internal/security/leaked-keys`（[API 規格](api-spec.md) §3.2.9）；掃描工具本身未實作 |
| R-SEC-03 | 不以明文或可逆加密儲存金鑰 | 只存 HMAC-SHA256 加 pepper 的雜湊（[ADR-017](../adr/adr-017-key-hash-hmac-and-hotpath-contract.md)） |
| R-SEC-04 | 傳輸一律加密 | 由 Gateway 與平台負責；API 可直接提供 HTTPS，非開發環境用明文時只警告（[傳輸加密](../operations.md#傳輸加密)） |
| R-SEC-05 | 支援請求簽章 | RFC 9421 簽章，由 scope 決定是否強制（[ADR-037](../adr/adr-037-http-message-signatures.md)） |
| R-SEC-06 | 恆定時間比較 | `ApiKey.MatchesHash` 用 `CryptographicOperations.FixedTimeEquals` |
| R-GEN-01 | 以密碼學安全亂數產生高熵金鑰 | 隨機段 160 bits，以十六進位表示（[ADR-047](../adr/adr-047-pepper-rotation-key-length-and-internal-tls.md)） |
| R-GEN-02 | 格式為前綴、隨機段、校驗碼 | 三段都必填；校驗碼不對的金鑰不查資料庫就拒絕（`ApiKeyFormat.IsWellFormed`） |
| R-GEN-03 | 完整金鑰只顯示一次 | 只在建立與輪替回應的 `rawKey` 出現 |
| R-STR-01 | 單向雜湊，不存明文，不用對稱加密儲存 | 系統產生的高熵金鑰用 HMAC-SHA256 加 pepper，不用慢速雜湊；此豁免不適用於人自己選的密碼 |
| R-STR-02 | 防止預先計算雜湊表 | 沒有逐把的 salt，以伺服器端 pepper 取代；隨機段本身無法預先計算（ADR-017） |
| R-GOV-01 | 金鑰綁定精細的 scope，每次請求檢查 | 驗證時比對 `requestedScope`；由 Gateway 依路由決定傳哪個 scope |
| R-GOV-02 | 每把金鑰有速率限制與配額 | 每把金鑰有設定並隨驗證結果回傳；執行限流由 Gateway 負責 |
| R-GOV-03 | 最小權限：不預設全功能，強制選 scope，提示過度授權 | 建立金鑰至少選一個已登錄的 scope；管理介面提示只勾需要的權限 |
| R-GOV-04 | Sandbox 與 Production 金鑰不可混用 | 驗證請求必填 `environment`，與金鑰的環境不同即拒絕（`ENVIRONMENT_MISMATCH`）；Gateway 要正確設定自己的環境 |
| R-VAL-01 | 雜湊比對用恆定時間 | 同 R-SEC-06；查找走雜湊唯一索引 |
| R-VAL-02 | 分層過濾，便宜的檢查先做 | 格式與校驗碼 → 雜湊查找 → 租戶狀態 → 金鑰狀態與到期 → 環境 → IP → scope |
| R-VAL-03 | 快取驗證結果，撤銷時主動失效 | 本系統不快取，每次直接查資料庫。是否快取由 Gateway 決定，撤銷等事件經 RabbitMQ 發布供清除（[SOP-04](../sop/sop-04-gateway-integration.md)） |
| R-ROT-01 | 零停機輪替，新舊並行 | 舊金鑰轉為 `Rotating`，新舊都通過驗證 |
| R-ROT-02 | 寬限期可設定，期滿撤銷舊金鑰 | 預設 24 小時，上限為平台設定（[平台設定](../operations.md#平台設定)）；期滿即拒絕，背景工作轉為 `Revoked` |
| R-ROT-03 | 每把金鑰有到期日與效期上限，到期前通知 | 上限依環境由平台設定，最長 365 天；輪替沿用原到期日；到期前以 webhook 通知。不要求定期強制輪替（[對照](../standards/README.md)） |
| R-REV-01 | 可依金鑰或 Consumer 立即撤銷 | 依金鑰撤銷，下一次驗證就生效；依 Consumer 一次撤銷未實作（可逐把撤銷或暫停整個租戶） |
| R-REV-02 | 撤銷必須填原因 | `reason` 必填，寫入稽核 |
| R-MON-01 | 依流量基線偵測異常，可自動鎖定 | 偵測規則支援固定門檻與基線倍數，動作為鎖定或通知 |
| R-MON-02 | 偵測異地同時使用 | `GEO_DISTANCE` 規則；要先設定 IP 網段與地點對照，沒有對照不會觸發 |
| R-AUD-01 | 管理操作可追溯、不可竄改，並匯出到外部 | 稽核含操作者、前後內容、原因與來源；執行期帳號不能改刪（[資料庫帳號](../operations.md#資料庫帳號)）。可手動匯出 JSON、CSV；推送到 SIEM 與 WORM 儲存未實作 |

## 4. 沒有做的功能

- Sidecar 與 SDK 驗證模式、系統內的驗證快取與失效廣播、熔斷器、租戶間的公平佇列、鎖定後自動解鎖、fail-open 選項。
- 依來源 ASN 降低速率限制。
- 開發者入口網；使用者用管理介面與 API。
- Email、Slack 等通知管道；通知只送到一個 webhook。

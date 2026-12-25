# 資安測試後的收斂：輪替、暫停與收回的語意，平台設定，安全事件

> Lead-in：對自建環境實際攻擊後，發現輪替、暫停租戶與收回 scope 都留有繞過既有管制的路徑，而登入異常與錯誤金鑰沒有留下紀錄。本 ADR 固化修正後的語意、哪些可由平台管理者調整，以及安全事件怎麼記。

---

## Status

Accepted (2026-12-24)

> 2026-12-25 註記：另加源碼與部署設定的掃描，見 `docs/adr/adr-049-security-scanning-and-parallel-ci.md`。

- 取代：ADR-035 中租戶暫停「維持不級聯」的效果（金鑰狀態仍不改寫，但驗證失敗，見 §3），以及 §6 中 PlatformAdmin 把 scope「收回為無主」的效果（見 §4）。
- 例外：ADR-034 Implementation Rule 1 的登出流程，見 §7。
- 同步項目（同 commit）：`docs/operations.md`、`docs/adr/README.md`、ADR-035 的 Status。規格文件（`docs/design/api-spec.md`、`docs/design/context-integration-spec.md`、`docs/detailed-design/`）隨各項實作的 commit 修改。

---

## Context

### 現況

下列都在自建環境重現過：

- 輪替產生的新金鑰使用全開的預設 policy：原金鑰限定的來源 IP 與限流，輪替一次就消失。
- 寬限期上限 365 天，而輪替中的金鑰不能暫停：先輪替再要求暫停，舊金鑰還能用一年。
- 暫停租戶只擋新建金鑰。既有金鑰照常通過驗證，還能輪替取得新金鑰。
- 收回 scope 的擁有權後，該 scope 變成無主且可用，等於開放給所有租戶。
- 關閉偵測規則、暫停租戶、修改 consumer 都沒有稽核；401、403 與跨租戶嘗試沒有任何紀錄。
- 版本庫裡公開的開發用簽章金鑰與 pepper，在 Production 也會被接受。

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| 稽核紀錄 | 誰改了什麼，不可竄改，逐筆保存 | ✅（補上缺漏的操作） |
| 安全事件 | 被拒絕的嘗試與登入，合併計數，有保留期限 | ✅ |
| 告警 | 依安全事件主動通知 | ❌（先有紀錄，另案處理） |
| 密碼錯誤 | 發生在 IdP，本系統看不到 | ❌（看 IdP 的登入紀錄） |

---

## Decision

### 1. 輪替沿用原金鑰的 policy

新金鑰的 IP 白名單與限流複製自原金鑰，與輪替同一交易。原金鑰查無 policy 時輪替失敗，不套用預設值。

```text
before：RotateKey → 新金鑰套用全開的預設 policy
after ：RotateKey → 新金鑰複製原金鑰的 policy；查無 policy → 失敗
```

### 2. 寬限期有平台上限，輪替中的金鑰可以暫停

上限預設 7 天，由平台設定調整（§5），只影響之後的輪替。暫停輪替中的金鑰不延長寬限期；寬限期在暫停期間到期，金鑰照樣撤銷。

### 3. 暫停租戶時，其金鑰驗證失敗

validate-key 在同一次查詢內讀取租戶狀態，暫停時回 `TENANT_SUSPENDED`。金鑰本身的狀態不變，租戶恢復後立即可用。Gateway 收到 `TenantSuspended` 時要清除該租戶的快取結果。這項失敗不計入該金鑰的失敗遙測，不會觸發自動鎖定。

```text
before：租戶 Suspended → 既有金鑰 valid: true
after ：租戶 Suspended → valid: false、TENANT_SUSPENDED；恢復 → valid: true
```

### 4. 收回 scope 擁有權即停用該 scope

狀態改為 `Disabled`：不能用於新建或輪替金鑰。沒有擁有者的 scope 以同一個操作停用。既有金鑰仍有效，收回前回報受影響的數量。要開放給所有租戶，須由 PlatformAdmin 明示核可；沒指定時沿用原本的簽章要求。

### 5. 哪些可以調整

| 設定 | 預設 | 範圍 |
|---|---|---|
| 寬限期上限 | 7 天 | 1–365 天 |
| 暫停租戶時停用其金鑰 | 是 | 是／否 |
| 安全事件保留天數 | 90 天 | 7–365 天 |

存於資料庫，只有 PlatformAdmin 能改，SecurityAdmin 可讀，每次變更進稽核並含變更前後的值。§1 與 §4 不提供關閉的選項。

### 6. 安全事件合併計數、有上限、不含機密

- 記錄：權杖被拒、角色不足、跨租戶被拒、平台角色存取租戶資料、API 金鑰與簽章驗證失敗、管理介面登入。
- 同一分鐘內相同的事件合併為一列並累加次數。每個副本每分鐘每種類型最多 500 種組合，其餘併入 `overflow`；已識別的金鑰另計，隨手編造的金鑰擠不掉它的紀錄。
- 不記權杖、金鑰、雜湊與請求內容；路徑只記路由樣式。未通過驗章的權杖，內容不可信，不記它宣稱的使用者。
- 寫入走有界通道，滿了就丟棄並累加指標，不拖慢請求。驗證成功的路徑不做任何額外工作。

```text
before：401 → 沒有紀錄
after ：401 → SecurityEvents：TOKEN_REJECTED、reason=expired、sourceIp、count += 1
```

### 7. 開發用機密在正式環境拒絕啟動；登出網址可帶 id_token_hint

非 Development 時，API 與管理介面比對公開的開發用機密的雜湊，相符即拒絕啟動。本機 compose 以明示的設定放行並記 Warning。

OIDC 登出依標準在導向 IdP 的網址帶 `id_token_hint`。這是 ADR-034「token 不進瀏覽器」的唯一例外：ID token 的 audience 是管理介面的 client，API 不接受。

### 本 ADR 不處理

告警規則、控制平面的速率限制、System 角色的拆分、scope 名稱的預占、撤銷已簽發的 access token。

---

## Rationale

### 為什麼輪替沿用與 scope 停用不做成選項

兩者關掉之後，都等於由沒有權限的人移除別人設的管制。提供開關只會多出一個可被誤設的漏洞；真的需要放寬時，各有明示的操作（改 policy、核可 scope）。

### 為什麼暫停租戶不改寫金鑰狀態

逐把改寫要在恢復時還原每把金鑰原本的狀態，容易把原本就被單獨暫停的金鑰一起放行。驗證時判定只多一個 join，且恢復立即生效。

### 為什麼安全事件不放進稽核表

稽核表不可刪除。讓未登入的呼叫端能不斷新增無法刪除的資料，本身就是一個阻斷服務的弱點。安全事件因此另存，可合併、有上限、會到期。

---

## Consequences

### Positive

- 四條繞過管制的路徑關閉，暫停租戶成為有效的應變手段。
- 登入異常與錯誤金鑰可查，後續告警有資料可用。
- 影響安全的管理操作都有操作者與前後值。

### Negative / Trade-offs

- 暫停租戶會立即中斷其線上流量。
  - Mitigation: 管理介面在確認視窗說明；不要這個效果的部署可在設定頁關閉。
- 來源很多的攻擊會讓部分細節併入 `overflow`。
  - Mitigation: 次數仍計入 `overflow`；需要逐筆來源時看 Gateway 的存取紀錄。
- API 異常終止時，最多遺失最後約 1 秒的安全事件。
  - Mitigation: 管理操作的稽核走 outbox，不受影響。
- validate-key 多讀租戶與設定。
  - Mitigation: 仍是一次往返；以 `docs/performance.md` 的方法前後對照。

---

## Alternatives Considered

### Alternative A: 暫停租戶時逐把暫停金鑰

Rejected. 恢復時無法可靠分辨哪些是租戶暫停造成的；金鑰多時也不是單一瞬間生效。

### Alternative B: 安全事件只寫應用程式日誌

Rejected. 管理者在介面上查不到，保留期限取決於各部署的日誌系統，後續告警也沒有一致的資料來源。

### Alternative C: 逐筆記錄每次失敗

Rejected. 寫入量由攻擊者決定，會占滿資料庫並拖累正常驗證。

### Alternative D: 平台設定放在部署設定檔

Rejected. 調整要重新部署，也不會留下是誰改的。

---

## Implementation Rules

1. 輪替的新金鑰在同一交易複製原金鑰的 policy；查無時輪替失敗。
2. 寬限期上限取自平台設定；暫停不得延長寬限期。
3. 租戶與平台設定在 validate-key 的合併查詢內讀取，不增加往返、不快取。租戶查無資料時驗證失敗。
4. 擁有權收回後 scope 為 `Disabled`；設定檔同步不得把它改回可用。
5. 平台設定的變更須進稽核，含前後值。新增設定項目前，先確認關閉它不會讓權限較低的人移除他人設的管制。
6. 安全事件不得含權杖、金鑰、雜湊、請求內容，也不得記錄未驗章權杖宣稱的身分。
7. 安全事件的寫入不得阻塞請求；每分鐘的組合數須有上限。
8. 新增會改變安全狀態的管理操作時，同時登記稽核。
9. 進版本庫、可用來偽造身分或工作階段的開發用機密（簽章金鑰、pepper、session 密碼、OIDC client secret）須列入啟動時的拒絕清單。
10. GitHub Actions 以 commit SHA 固定；`.github/workflows/security-scan.yml` 每週檢查套件與 image。
11. **驗收**：

   ```bash
   git --no-pager grep -nE 'uses: [^ ]+@v[0-9]' -- .github/workflows
   # 預期 0 命中
   ```

12. 任何提案修改 1–11，必須先開新 ADR。

# 請求簽章：RFC 9421 非對稱簽章金鑰，由 scope 決定是否強制

> Lead-in：API 金鑰是持有者令牌，外洩即可冒用，也無法證明內容未被竄改或重送。`docs/design/prd.md` R-SEC-05 要求支援請求簽章作為高級驗證模式，`docs/design/design-doc.md` §10.2 列為未來演進。對外 API 與含個資的內部 API 已成為實際需求，本 ADR 定案做法。

---

## Status

Accepted (2026-12-23)

部分取代：演算法、假公鑰與測試向量要求由 `docs/adr/adr-055-retire-p256-use-p384.md` 取代（P-256 改為 P-384），其餘決策不變。

同步項目：`docs/design/api-spec.md` §3.2／§4.1、`docs/design/design-doc.md` §6.2 與 §10.2、`docs/design/prd.md` R-SEC-05 註記、`docs/detailed-design/key-lifecycle.md`、`docs/design/context-integration-spec.md` §4.7、`docs/operations.md`、`README.md`。

裁決依據：使用者 2026-12-23 確認需求為「對外 API，或含個資而供公司其他團隊使用的 API」，指示採 RFC 標準格式、不是全做就是後台可選，並要求以業界資安最佳實務取代參考文章的缺陷。

---

## Context

### 現況

- `POST /api/internal/v1/validate-key` 收完整金鑰字串，比對 `KeyHash`（ADR-017）；請求的方法、路徑、內容都不在驗證範圍。
- `docs/design/prd.md` R-STR-01 禁止以可還原形式儲存金鑰。HMAC 簽章要求伺服器持有共享祕密的原文，與此直接衝突。
- `docs/adr/adr-029-validation-funnel-execution-side.md` 規定驗證漏斗只在本系統內執行。
- 系統尚未上線，沒有既有金鑰需要相容。

### 參考文章的缺陷與本 ADR 的對應

| 文章做法 | 問題 | 本 ADR |
|---|---|---|
| 自訂 canonical string | 正規化規則不全，互通困難 | RFC 9421 |
| 可選 HMAC，祕密以 AES 加密保存 | 資料庫與主金鑰外洩即可偽造 | 只收非對稱，伺服器只存公鑰 |
| 時間窗 ±300 秒，nonce 只留 300 秒 | 客戶端時鐘偏快時可重送 | nonce 保留到該簽章不可能再被接受為止 |
| 先寫 nonce 再驗簽章 | 知道公開的 key id 就能灌爆儲存 | 驗簽與內容摘要通過後才寫 nonce |
| 未簽 Host、Content-Type | 可轉送到別的服務或改變內容解讀 | 皆為必簽 |
| 錯誤碼區分金鑰狀態 | 可探測金鑰是否存在 | 簽章未通過前一律同一個錯誤 |

---

## Decision

### 1. 金鑰有兩種憑證類型

| `credentialType` | 伺服器保存 | 使用方送出 |
|---|---|---|
| `Bearer` | `KeyHash` | 完整金鑰（現行方式） |
| `Signature` | 公鑰（SPKI）與其 RFC 7638 thumbprint | 簽章；祕密從不離開使用方 |

類型建立後不可變。`Signature` 金鑰沒有 bearer 祕密，因此無法降級使用。同一租戶內一把公鑰只能登記一次（含已撤銷者，輪替必須換新）；不同租戶可以登記同一公鑰且互不透露，跨租戶拒絕會讓一個租戶探得別人登記過什麼，而 `keyid` 在簽章內，不會混淆金鑰。公鑰由使用方提供；私鑰不得送進本系統，管理介面可在瀏覽器內產生金鑰對並只上傳公鑰。

### 2. 是否強制由 scope 決定

`ScopeRegistryEntry.RequiresSignature`。金鑰只要含一個這樣的 scope，就必須是 `Signature`；驗證時也再檢查一次，因此事後開啟在驗證端立即生效；Gateway 快取依失效事件或到期（開啟時的 `ScopeSignatureRequirementChanged` 列入主動快取失效事件，失效範圍是該 scope 的所有 `Bearer` 結果，見 docs/design/context-integration-spec.md §4.7）。

- 團隊註冊的 scope 預設需要簽章；平台管理員核可時可明確改為不需要。
- 設定檔登錄的新 scope 依 `ScopeRegistry:RequireSignatureByDefault`，預設 `true`。
- 事後開啟且有 Bearer 金鑰受影響時，須帶 `force` 確認。
- 驗證時的 `SIGNATURE_REQUIRED` 不計入金鑰的失敗指標：這是政策變更，不是攻擊訊號；計入會讓開啟要求的瞬間自動鎖定仍在使用的金鑰，關回後也無法立即恢復。

### 3. 簽章 profile（RFC 9421 §1.4 要求應用自訂的項目）

```http
Signature-Input: sig1=("@method" "@authority" "@path" "@query" "content-type" "content-digest");created=1766480000;nonce="…";keyid="<keyId>";tag="apikeymgmt-v1"
Signature: sig1=:…:
Content-Digest: sha-256=:…:
```

| 項目 | 規則 |
|---|---|
| 必簽元件 | `@method`、`@authority`、`@path`、`@query`；有內容時加 `content-digest`、`content-type` |
| 其他元件 | 無法由驗證輸入重建者一律拒絕；元件不可重複、不可帶參數 |
| 必要參數 | `created`、`nonce`、`keyid`、`tag="apikeymgmt-v1"`；`expires` 可選且只會縮短效期；`alg` 可省，若出現必須與金鑰登記者一致 |
| 演算法 | `ecdsa-p256-sha256`，由金鑰登記決定；簽章為 64 bytes 的 r‖s |
| 時間 | `created` 不得早於現在 300 秒，不得晚於現在 60 秒 |
| nonce | 22 至 128 個 base64url 字元（至少 128 bit） |
| 多重簽章 | 只看帶本 tag 者，必須恰有一個；其他簽章忽略 |
| scheme 與 `@authority` | 只支援 https。`@authority` 轉小寫並只去除 `:443`，其他埠（含 `:80`）原樣保留 |
| `@query` | 沒有 query 時為單一 `?`（RFC 9421 §2.2.7） |
| `@signature-params` | 由解析後的結構依 RFC 9421 §2.3 重新序列化，不截取原字串；參數順序照送來的 |
| 有無內容 | 以 `bodySha256` 是否等於空位元組的 SHA-256 判定。有內容時 `content-digest`、`content-type` 必簽且欄位須存在；沒有內容時不強制，但列入簽章者仍須存在且正確 |
| `Content-Encoding` | 不在本 profile 內 |
| 內容 | `Content-Digest` 必須含 `sha-256`，且等於 Gateway 對實際收到內容計算的值 |

### 4. 驗證留在本系統，Gateway 只提供事實

`validate-key` 接受 `apiKey` 或 `signature` 二擇一：

```json
{
  "signature": {
    "method": "POST", "authority": "api.example.com", "path": "/orders", "query": "?a=1",
    "contentType": "application/json", "contentDigest": "sha-256=:…:", "bodySha256": "<Base64>",
    "signatureInput": "sig1=(…)…", "signature": "sig1=:…:"
  },
  "sourceIp": "203.0.113.42", "requestedScope": "orders:write"
}
```

Gateway 的義務：`authority` 用對外的主機名稱而非改寫後的；`path`／`query` 用原始未解碼的值；帶 `Content-Encoding` 的請求直接回 415，不呼叫驗證；`bodySha256` 由它自己對原始內容計算，不得抄 header；內容在驗證通過前不得轉發。

`requestedScope` 由 Gateway 決定，系統無從查核它是否對應實際被呼叫的資源，因此：

- 決定 `requestedScope` 所用的路徑解讀必須與上游相同。路徑含可省略的百分比編碼（unreserved 字元被編碼）、`;` 參數、`.`／`..` 片段、編碼斜線（`%2F`、`%5C`）者應拒絕，不呼叫驗證，也不由 Gateway 改寫後放行。
- 路由規則比對採最長前綴，不依設定順序。


### 5. 驗證順序

解析 → 以 keyid 找公鑰 → 驗簽 → 時間窗 → 內容摘要 → 寫入 nonce → 狀態與到期 → IP → scope。

- 驗簽通過之前的任何失敗，包括金鑰不存在，一律回 `SIGNATURE_INVALID`／401。keyid 查無金鑰或指向非簽章金鑰時，仍對固定的公開測試公鑰（RFC 9421 §B.1.3）做一次等價驗章；時間窗在驗章之後判斷，未知與已知 keyid 的失敗走相同步驟，回應時間不透露 keyid 是否存在。
- nonce 在驗簽與內容摘要通過後立即以唯一鍵插入判定，早於狀態、IP、scope；重複一律回 `SIGNATURE_REPLAYED`／401，不透露後續檢查的結果，也不計入金鑰的失敗指標。理由：若被後續檢查拒絕的請求不記 nonce，抄到它的人可在時間窗內反覆重送，累積失敗率觸發自動鎖定。寫入前已驗過簽章，未持私鑰者無法灌爆儲存。
- 簽章無效的請求**不計入該金鑰的失敗指標**。keyid 是公開的，否則任何人都能用假簽章觸發自動鎖定，讓合法使用方斷線。

### 6. nonce 存 PostgreSQL

表 `SignatureNonces(KeyId, Nonce)` 為主鍵，另存 `ExpiresAt = created + 300 秒`，背景工作定期清除。

### 7. 簽章模式的回應不可快取

每個請求都要重新驗證，回應帶 `cacheable: false`；`Bearer` 維持 `true`（ADR-029 §4）。

### 8. 不在本 ADR 範圍

回應簽章、mTLS、HMAC、Ed25519、Gateway 產品本身。`samples/` 只提供參考實作。

---

## Rationale

### 為什麼綁在 scope 而不是讓建立金鑰的人選

需要保護的是 API 與資料。讓使用方自己選，等於讓最想省事的人決定個資 API 的防護強度。

### 為什麼 nonce 不放 Redis

重送防護需要「記住了就不能忘」。Redis 的淘汰、重啟與非同步複寫切換都會遺失紀錄。資料庫本來就是驗證的必要相依，不會多一個停擺點。

### 為什麼只支援 P-256

.NET 與各語言標準函式庫、瀏覽器 WebCrypto、HSM 都原生支援，不必為密碼學引入第三方套件。演算法由金鑰登記決定，日後可加而不影響既有金鑰。

### 為什麼不由 Gateway 驗章

撤銷要立即生效，狀態、IP、scope 判定也都在這裡；分兩處會出現不一致的窗口。

---

## Consequences

### Positive

- 祕密不再隨請求傳送，日誌或代理外洩不會導致冒用。
- 內容竄改、跨服務轉送與重送都會被拒絕。
- 資料庫外洩也無法偽造請求。

### Negative / Trade-offs

- 使用方要實作簽章，時鐘也要準。
  - Mitigation: 採標準格式，附 C# 與 Node 範例和測試向量；錯誤文件列出常見原因。
- 每個簽章請求多一次資料庫寫入，且不能快取。
  - Mitigation: 效能 smoke 納入此路徑並套用同一門檻（P99 < 50ms、≥ 100 RPS）。
- 網路逾時後照原樣重送會被當成重放。
  - Mitigation: 文件要求重試時重新簽章；業務上的重複執行由業務 API 的冪等鍵處理。
- Gateway 若抄 header 而不自己算雜湊，內容保護就失效。
  - Mitigation: 契約明文規定，參考 Gateway 與反例測試示範。

---

## Alternatives Considered

### Alternative A: 照參考文章實作

Rejected. 缺陷見 Context 對照表。

### Alternative B: 所有金鑰一律簽章

Rejected. 低敏感的內部 API 要承擔同樣的整合成本；而預設值已是需要簽章，等於安全的選擇不必額外動作。

### Alternative C: mTLS

Rejected. 需要 PKI 與每個使用方的憑證管理；TLS 在 Gateway 終止後，內容完整性也無從保證。

### Alternative D: HMAC（RFC 9421 `hmac-sha256`）

Rejected. 伺服器必須保存可還原的祕密，違反 R-STR-01。

---

## Implementation Rules

1. 伺服器只保存公鑰；收到私鑰格式的輸入一律拒絕，且不得寫入日誌。
2. 演算法取自金鑰登記，不取自請求。
3. 驗簽通過前的失敗回應不得區分原因，也不得計入金鑰的失敗指標。
4. nonce 只在驗簽與內容摘要通過後寫入（不早於此，也不晚於狀態、IP、scope 檢查），保留到 `created` 時間窗結束之後。
5. 以 RFC 9421 附錄 B 的測試向量與至少一個獨立實作交叉驗證。
6. 任何提案修改 1–5，必須先開新 ADR。

# 安全事件告警、指標匯出，以及暫停的權限分級

> Lead-in：ADR-039 讓登入異常與錯誤金鑰有紀錄可查，但沒有人會主動被通知；維運手冊要人觀察的指標也沒有送到任何地方。本 ADR 固化告警的規則與通知節奏、指標怎麼離開行程，並補上租戶管理員可自行解除資安暫停的漏洞。

---

## Status

Accepted (2026-12-24)

- 取代：ADR-039「本 ADR 不處理」中的告警規則。
- 同步項目（同 commit）：`docs/operations.md`、`docs/adr/README.md`、`deploy/monitoring/prometheus-rules.yaml`。規格文件（`docs/design/api-spec.md`、`docs/detailed-design/key-lifecycle.md`）隨各項實作的 commit 修改。

---

## Context

### 現況

- `SecurityEvents` 有資料，但要有人打開頁面才會發現攻擊。
- `docs/operations.md` 要維運者留意 `apikeymgmt.validation.shed` 等指標；程式有累加，卻沒有任何匯出器，實際上看不到。
- 資安管理員暫停可疑金鑰後，`ResumeKey` 允許 TenantAdmin 恢復：

```csharp
// ResumeKeyEndpoint
.RequireAuthorization(policy => policy.RequireRole("SecurityAdmin", "TenantAdmin", "PlatformAdmin"));
```

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| 偵測規則與警報（`/alerts`） | 單一金鑰的用量異常，屬於某個租戶，可自動鎖定 | ❌（ADR 既有設計不變） |
| 安全事件告警（`/security-alerts`） | 被拒絕的嘗試累積到門檻，屬於整個平台，只通知 | ✅ |
| 指標告警 | 系統過載、紀錄遺失，由監控系統判斷 | ✅（匯出與規則範例） |

---

## Decision

### 1. 四種固定的告警，門檻可調

| 類型 | 依據 | 分組 | 預設 |
|---|---|---|---|
| `KEY_GUESSING` | 查無金鑰、金鑰格式錯誤 | 來源 IP | 5 分鐘 50 次 |
| `TOKEN_FORGERY` | 權杖驗章失敗、內容不合 | 來源 IP | 5 分鐘 20 次 |
| `CROSS_TENANT_ATTEMPT` | 存取別的租戶被拒 | 使用者 | 5 分鐘 1 次 |
| `REVOKED_KEY_USED` | 已撤銷的金鑰仍被使用 | 金鑰 | 60 分鐘 10 次 |

併入 `overflow` 的事件沒有來源，仍計入前三種，以「來源分散或不明」成立告警。
每種可停用、可調門檻與時間範圍，另有一個共用的冷卻時間（預設 60 分鐘）。只有 PlatformAdmin 能改，變更進稽核。
告警只通知，不自動封鎖。

### 2. 同一件事一筆告警，通知有節奏

- 同一類型、同一目標，未結案前只有一筆，持續累加次數。
- 冷卻時間內不重複通知；期滿仍在發生才再通知，並附累計次數。
- 同一類型的多個目標合併成一則，兩則之間至少隔 5 分鐘。
- 「確認」後不再通知但繼續計數；「結案」後要有新的事件達到門檻才會再開。
- 每種類型最多 1,000 筆未結案；7 天沒有再發生的由系統結案。

```text
攻擊者換 200 個來源 IP
before：沒有人知道
after ：200 筆告警、每 5 分鐘最多一則通知，列出次數最多的 10 個來源與總數
```

### 3. 先存檔再通知

告警與「待通知」同一次存檔，送達後才清除；送不出去就在下一輪重送。可能重複，不會遺漏。

### 4. 指標以 OTLP 推送，沒設定就不收集

設定 `OTEL_EXPORTER_OTLP_ENDPOINT` 時啟用，其餘沿用 OpenTelemetry 標準環境變數。API 不新增對外的 `/metrics` 端點。
只送自訂指標、HTTP 請求、.NET 執行階段與資料庫連線池；標籤不得含租戶、金鑰、使用者、來源 IP 或連線字串。

```text
before：CreateCounter(...)            → 沒有人讀；第一次發生前該指標不存在
after ：CreateObservableCounter(...)  → 啟動就送出 0，第一次增加也看得到
```

### 5. 資安層級的暫停，只有資安層級能解除

SecurityAdmin 與 PlatformAdmin 下的暫停記在金鑰上；TenantAdmin 恢復時回 403 `RESUME_REQUIRES_SECURITY_ADMIN`。TenantAdmin 自己下的暫停仍可自行恢復。
資安層級可以對租戶已暫停的金鑰再下一次暫停，成為資安暫停。
升版前就在暫停中的金鑰查不到是誰下的，一律視為資安暫停。

```text
before：SecurityAdmin 暫停 → TenantAdmin 恢復 → 金鑰可用
after ：SecurityAdmin 暫停 → TenantAdmin 恢復 → 403；SecurityAdmin 恢復 → 可用
```

### 本 ADR 不處理

自動封鎖來源、自訂告警規則、依對象分流的通知管道、分散式追蹤與日誌匯出、管理介面本身的指標。

---

## Rationale

### 為什麼不併入既有的偵測規則

偵測規則屬於租戶、以金鑰為對象，還能觸發自動鎖定。安全事件多半沒有租戶也沒有金鑰，合在一起要把這些欄位都改成可空，並讓「鎖定」對來源 IP 變得沒有意義。

### 為什麼規則種類固定

可自訂條件的規則引擎需要介面、驗證與說明，而目前已知要防的就是這四件事。新增一種只需要一段程式與一個 ADR 判斷。

### 為什麼不自動封鎖來源

來源 IP 可能是公司出口或共用代理，自動封鎖會讓攻擊者能替別人觸發停用。封鎖由 Gateway 或防火牆依通知決定。

### 為什麼推送而不是開 `/metrics`

.NET 的 Prometheus 端點套件仍是 beta。多開一個端點也多一個要保護的入口。Prometheus 3 與 OpenTelemetry Collector 都能直接收 OTLP。

---

## Consequences

### Positive

- 猜金鑰、偽造權杖與跨租戶嘗試在約一分鐘內通知到人。
- 過載、紀錄遺失與通知失敗都看得到。
- 資安處置不會被受調查的一方解除。

### Negative / Trade-offs

- 把次數壓在門檻以下、或分散到大量來源的攻擊不會成立單一來源的告警。
  - Mitigation: 每分鐘超過 500 種組合會併入 `overflow` 而成立告警；門檻可調低；安全事件頁仍可查。
- 某一類型已有 1,000 筆未結案時，新的來源不再單獨成立告警。
  - Mitigation: 併入「來源分散或不明」的告警並照常通知，否則攻擊者先填滿名額就能隱身；閒置的告警會自動結案騰出空間。
- 確認之後，同一目標不再通知，直到結案。
  - Mitigation: 介面與手冊都提醒處理完要結案。
- 沒有設定 webhook 時，通知只在日誌與管理介面。
  - Mitigation: 啟動時記 Warning；High 以 Warning、Critical 以 Error 等級寫入日誌。
- 資安層級暫停後，租戶無法自行恢復服務。
  - Mitigation: 介面說明要找誰；PlatformAdmin 也能解除。
- 啟用指標後，每個請求多一次量測。
  - Mitigation: 以 `docs/performance.md` 的方法前後對照；不設定端點就沒有這項成本。

---

## Alternatives Considered

### Alternative A: 只靠監控系統對指標設告警

Rejected. 指標不能帶來源 IP 與使用者（數量無上限），通知只能說「有人在猜金鑰」，說不出是誰。

### Alternative B: 每次事件即時通知

Rejected. 通知數量由攻擊者決定，等於幫他癱瘓值班的人。

### Alternative C: 由 Prometheus 抓取 `/metrics`

Rejected. 需要 beta 套件與新的入口；需要抓取模式的環境可在 Collector 端轉換。

### Alternative D: 直接禁止 TenantAdmin 恢復任何金鑰

Rejected. 租戶因維護自行暫停的金鑰，也得找資安管理員才能恢復。

---

## Implementation Rules

1. 安全事件告警只讀 `SecurityEvents`，在資料庫內彙總；不得在請求路徑上評估。
2. 同一類型與目標最多一筆未結案告警，由資料庫的唯一索引保證；每種類型的未結案總數須有上限，達到上限時仍須通知。
3. 通知失敗時保留待通知狀態；同一類型兩則通知之間至少 5 分鐘。
4. 結案後，只有結案時間之後的事件能開新告警。
5. 通知內容不得含權杖、金鑰、雜湊；目標只能是來源 IP、已驗證的使用者或金鑰識別碼。
6. 告警設定、確認與結案都進稽核。
7. 指標標籤不得含租戶、金鑰、使用者、來源 IP 或連線字串。
8. 用來判斷「有沒有發生過」的計數器以 observable counter 實作，從啟動就有 0 值。
9. 能讓金鑰恢復可用的操作，都要檢查是否為資安層級的暫停。
10. **驗收**：

   ```bash
   git --no-pager grep -nE 'CreateCounter<' -- backend/src ':!backend/src/KeyLifecycle/ValidateKey/SignatureMetrics.cs'
   # 預期 0 命中（簽章拒絕依 reason 分類，值在發生前未知，是唯一例外）
   ```

11. 任何提案修改 1–10，必須先開新 ADR。

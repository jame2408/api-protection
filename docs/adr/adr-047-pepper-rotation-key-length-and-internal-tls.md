# pepper 可更換、金鑰加長、API 內建 HTTPS

> Lead-in：pepper 原本不能更換，外洩時只能讓所有金鑰一起失效；金鑰扣掉公開的末四碼後低於 128 bits；叢集內的 API 是明文。三者在上線前處理成本最低，本 ADR 一併定案。

---

## Status

Accepted (2026-12-25)

- 修改：ADR-017 Implementation Rule 1（隨機段長度）、Rule 2（`IApiKeyHasher` 的介面）、Rule 3（單一 pepper）。其餘規則不變，包括一律用 HMAC-SHA256 與恆定時間比較。
- 補充：ADR-034 §3 的部署形態。
- 同步項目（同 commit）：`docs/adr/README.md`。`docs/design/api-spec.md` 隨實作的 commit 修改；手冊、SOP-01、SOP-04、SOP-05 與 `docs/standards/` 另以文件 commit 更新。

---

## Context

### 現況

- ADR-017 §4 把 pepper 更換延後處理。NIST SP 800-57 建議這類金鑰最長使用約兩年，ASVS 5.0.0 11.2.2 要求能更換。
- 金鑰隨機段 128 bits，但末四碼是由完整金鑰算出的校驗碼，會存進資料庫並顯示在畫面上，等於公開 16 bits。
- 管理介面與 Gateway 以 `http` 呼叫 API，能在叢集網路監聽的人可以取得完整金鑰與管理者權杖。台灣防護基準「普」級即要求身分驗證資訊不以明文傳輸。

### 易混淆概念釐清

| 概念 | 是什麼 | 本 ADR 是否規範 |
|---|---|---|
| pepper 更換 | 換掉伺服器端的雜湊祕密 | ✅ |
| 金鑰輪替 | 使用方換掉自己的金鑰 | ❌ |
| 對外 HTTPS | 由 Ingress 或 Gateway 終止 | ❌ |

---

## Decision

### 1. 同時接受目前與上一個 pepper

`ApiKeyHashing:Pepper` 是目前的，`ApiKeyHashing:PreviousPepper` 只在更換期間設定。新金鑰一律用目前的；驗證先用目前的查，查不到才用上一個。

```text
before：換 pepper → 所有金鑰立刻失效
after ：設定新舊兩個 → 舊金鑰照常可用 → 使用方陸續重建 → 移除舊的
```

沒有設定上一個 pepper 時，熱路徑的查詢次數與雜湊次數不變。每把金鑰記下所用 pepper 的短識別碼，管理端可查詢還有多少金鑰停在舊的。

### 2. 隨機段加長為 160 bits

扣掉公開的 16 bits 後仍高於 128 bits。系統尚未上線，不相容舊長度。

### 3. API 可直接提供 HTTPS

以 Kestrel 標準設定實作，提供 `deploy/k8s/components/api-tls`。已由 service mesh 或 CNI 加密的環境設定 `Security:InternalTrafficEncrypted=true`；兩者都沒有時，非開發環境啟動會警告。

### 本 ADR 不處理

自動改寫舊金鑰的雜湊、用 HSM 或 KMS 保管 pepper、API 與 Gateway 之間的雙向憑證。

---

## Rationale

### 為什麼驗證時不順便改寫成新雜湊

那會讓熱路徑每次都可能寫資料庫。金鑰最長 365 天，自然汰換就足夠。

### 為什麼不直接要求使用 service mesh

許多環境沒有。內建 HTTPS 讓最小部署也能加密，有 mesh 的環境則不必做兩次。

### 為什麼明文只警告

是否已由平台加密，應用程式無從得知；拒絕啟動會擋掉正當的部署。

---

## Consequences

### Positive

- pepper 可以定期更換，也能在懷疑外洩時有計畫地換掉。
- 不依賴外部元件就能滿足叢集內加密。

### Negative / Trade-offs

- 更換期間，查無金鑰與舊 pepper 的金鑰每次驗證多查一次資料庫。
  - Mitigation: 只在更換期間；啟動時警告提醒完成後移除。
- 滾動更新時，還沒重啟的副本不認得以新 pepper 建立的金鑰。
  - Mitigation: SOP-05 要求更新完成前不要建立或輪替金鑰。
- pepper 已外洩時，更換期間舊的仍被接受。
  - Mitigation: SOP-05 說明要立即失效就不設定上一個，並重發全部金鑰。
- 切換到內建 HTTPS 需要所有呼叫端同時改用 `https`。
  - Mitigation: SOP 安排維護時段；首次部署就啟用則沒有這個問題。

---

## Alternatives Considered

### Alternative A: 維持不可更換

Rejected. 外洩時唯一的選擇是全部中斷。

### Alternative B: 支援任意多個 pepper

Rejected. 每多一個，查無的金鑰就多查一次；兩個足以完成任何一次更換。

### Alternative C: 不再保存末四碼

Rejected. 使用者靠它在清單中辨認金鑰，加長隨機段的代價更小。

### Alternative D: 以 sidecar 代理終止 TLS

Rejected. 多一個要維護與修補的元件，而 Kestrel 本身就支援。

---

## Implementation Rules

1. 新金鑰只能以目前的 pepper 雜湊；上一個 pepper 只用於查詢。
2. 沒有設定上一個 pepper 時，驗證不得多算雜湊或多查資料庫。
3. pepper 的識別碼必須單向，日誌與回應不得出現 pepper 或金鑰雜湊。
4. 金鑰的有效熵扣除任何會公開或保存的部分後，不得低於 128 bits。
5. 非開發環境以明文提供 API，且沒有聲明平台已加密時，啟動須警告。
6. 內建 HTTPS 只能啟用 TLS 1.2 以上；1.2 只接受 ECDHE 加 AEAD 的套件，且要有實際連線的檢查。
7. 任何提案修改 1–6，必須先開新 ADR。

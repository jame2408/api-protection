# 停用 P-256：請求簽章改用 P-384，權杖不收 ES256

> Lead-in：ADR-037 的請求簽章只支援 P-256，登入權杖也接受 ES256。2026 年 12 月起，OWASP 與主要瀏覽器廠商陸續淘汰 P-256。本專案尚未上線，沒有舊金鑰要相容，本 ADR 直接改用 P-384，不設並存期。

---

## Status

Accepted (2026-12-27)

- 取代：ADR-037 Decision §3 的「演算法」列、§5 的假公鑰、Rationale「為什麼只支援 P-256」、Implementation Rule 5 的測試向量要求；`docs/standards/README.md`「P-256 現在核可，量子電腦卻能破解」的立場。ADR-037 其餘決策不變。
- 取代：ADR-052 Decision §2 的每副本 5,000 RPS，改為 2,000（Decision §5）。
- 裁決依據：使用者 2026-12-27 核准直接停用 P-256、權杖移除 ES256 但暫留 RS256；看過容量數字後選擇調低規劃值，不加公鑰快取。
- 同步項目：見 Decision §7。

---

## Context

### 現況

```csharp
// SignaturePublicKey：請求簽章只有一種演算法
public const string Algorithm = "ecdsa-p256-sha256";

// ControlPlaneAuthentication 的 AsymmetricAlgorithms：API 接受 ES256
SecurityAlgorithms.EcdsaSha256, SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512,
```

管理介面以 `openid-client` 驗 ID token，沒有限定演算法：IdP 在 discovery 宣告什麼就收什麼，包含 ES256。

`docs/standards/README.md` 寫「現在不換」，`docs/standards/cryptography.md` 規劃 2035 年前才停止接受 P-256。這兩處以量子電腦為前提，與下列外部變化衝突。

### 外部變化

| 來源 | 內容 |
|---|---|
| [OWASP JWT Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/JSON_Web_Token_Cheat_Sheet.html)（2026-12-05，[PR #3126](https://github.com/OWASP/CheatSheetSeries/pull/3126)） | ES256："Not recommended. P-256 is treated as broken; replace now."；需要傳統演算法時優先用 ES384 |
| [OWASP PQC Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Post_Quantum_Cryptography_Cheat_Sheet.html) | 所有 P-256 的 ECDSA 與 ECDH 都要汰換，不限 JWT |
| [Microsoft Edge](https://blogs.windows.com/msedgedev/2026/12/04/post-quantum-certificate-changes-coming-to-microsoft-edge/)、Chrome | 2027-03-15 起不信任使用 P-256 金鑰的 CA |

### 證據的限度

「P-256 已被破解」沒有公開證明，我們查閱的來源也都沒有提到已發表的攻擊。[Bruce Schneier](https://www.schneier.com/blog/archives/2026/12/nsa-urging-transition-to-post-quantum-cryptography.html) 轉述匿名來源並表示不知道細節；[Filippo Valsorda](https://words.filippo.io/nsa-advisory/) 是由 NSA 公告推論；OWASP ASVS 5.0 附錄 C 仍核可 P-256。本決策是預防措施，不是對已證實弱點的修補。

---

## Decision

### 1. 請求簽章只收 `ecdsa-p384-sha384`

| 項目 | 原本 | 改為 |
|---|---|---|
| 演算法 | `ecdsa-p256-sha256` | `ecdsa-p384-sha384`（RFC 9421 §3.3.5） |
| 公鑰 | P-256 SPKI，91 bytes | P-384 SPKI，120 bytes，仍只收未壓縮點 |
| 簽章 | r‖s，64 bytes | r‖s，96 bytes |
| 指紋（RFC 7638） | `"crv":"P-256"` | `"crv":"P-384"`，雜湊仍為 SHA-256 |

P-256 公鑰一律以 `VALIDATION_ERROR:public_key_invalid` 拒絕，沒有設定可以重新開啟。`Content-Digest` 維持 `sha-256`，它與曲線無關。

### 2. 演算法的細節集中在一處

曲線、SPKI 開頭、座標長度、簽章長度、雜湊與演算法名稱都由 `SignaturePublicKey` 定義，後端其他程式不得另寫常數：

```csharp
// before（SignatureProfile）
private const int SignatureLength = 64;
// after
{ Length: SignaturePublicKey.SignatureLength }
```

演算法仍由登記的公鑰決定，不取自請求。資料庫存的是 SPKI，本身就標明曲線，不加欄位、不需要 migration。只有一種演算法時不建立介面或登錄表。

### 3. 假公鑰一起換

查無 keyid 時用來驗章的假公鑰改為 P-384，否則未知 keyid 會明顯較快，透露金鑰是否存在。公鑰由本專案產生，私鑰產生後即丟棄；測試以同時產生的固定簽章證明它會走完整個驗章運算。

### 4. 權杖不收 ES256

- API：從 `AsymmetricAlgorithms` 移除 `EcdsaSha256`。
- API 也檢查簽章金鑰，小於 384 bits 一律拒絕。JWT 函式庫不核對曲線與演算法是否相符：IdP 若仍公布 P-256 公鑰，持有其私鑰的人把標頭寫成 `ES384` 就能繞過白名單。
- 管理介面：ID token 標頭的 `alg` 是 `ES256` 時登入失敗，即使 IdP 宣告支援。
- RS256 暫時保留。IdP 的建議設定為 ES384 或 PS256。

```csharp
// after
SecurityAlgorithms.EcdsaSha384, SecurityAlgorithms.EcdsaSha512,
```

### 5. 容量以每副本 2,000 RPS 規劃

約為實測上限 3,906 RPS 的一半，前提不變：每副本 2 顆 CPU。流量更高時加副本。

| 可持續 RPS（2 顆 CPU） | P-256 | P-384 |
|---|---|---|
| 混合流量，單一副本 | ≥ 7,451（階梯頂端，3 次） | 3,906（3 次相同） |
| 混合流量，兩個副本 | 未重量 | 7,813（6,250–7,813，3 次） |
| 只有簽章，單一副本 | 4,768（3 次相同） | 1,250（1 次） |

### 6. 不在本 ADR 範圍

- 停用 RS256、對稱金鑰模式（HS256）、Bearer 金鑰的 HMAC-SHA256。
- 後量子簽章：ML-DSA-65 的簽章會超過 `Signature` 欄位的 4 KiB 上限，也會逼近管理介面 cookie 的 7,000 字元上限，採用時另開 ADR。
- Ingress 與 Gateway 的 TLS 設定由平台負責；本專案只在上線檢查表要求確認。

### 7. 同步項目

與請求簽章的程式同一個 commit：

- `docs/adr/adr-037-http-message-signatures.md`（Status 註記）、`docs/adr/README.md`
- `docs/design/api-spec.md`、`docs/design/design-doc.md` §10.2
- `docs/standards/README.md`、`docs/standards/cryptography.md`（清冊、後量子時程）
- `docs/sop/sop-13-api-consumer-onboarding.md`、`README.md`、`samples/request-signing/README.md`
- `docs/sop/README.md` 上線檢查表：對外憑證鏈沒有使用 P-256 金鑰的 CA；檢查方法在 `docs/operations.md`
- `docs/performance.md`、`docs/performance-patterns.md`、`docs/sop/sop-11-capacity-check.md`、`docs/adr/adr-052-api-cpu-headroom.md`（Status 註記）、`tasks/checkpoint.md`、`tasks/todo.md`

與權杖白名單的程式同一個 commit：`docs/design/api-spec.md` 的 OIDC 列、`docs/standards/cryptography.md` 的 IdP 列、`docs/operations.md`「身分提供者（OIDC）」。

---

## Rationale

### 為什麼現在換，不等證據

上線後要換，每個使用方都得重新產生金鑰、改程式並登記；現在只改本專案。就算 P-256 最後證明沒有問題，代價也只是驗章較慢。

### 為什麼選 P-384

它是 RFC 9421 已登錄的演算法，.NET、Node、WebCrypto 與 OpenSSL 都支援，不必引入第三方套件，也是 OWASP 指定的傳統替代方案。

### 為什麼保留 RS256

OWASP 列為不建議，但沒有說它已被破解。它是 OIDC 最普遍的簽章演算法，許多 IdP 預設使用；直接拒收會讓這些環境無法登入。

---

## Consequences

### Positive

- 請求簽章與權杖都不再依賴 P-256。
- 沒有並存期，不必處理降級與兩套金鑰。
- 下次換演算法時，後端的請求簽章只需改一個檔案。

### Negative / Trade-offs

- 驗章變慢，容量下降。在正式映像內，載入公鑰加驗章由約 129 µs 增為約 1,000 µs，其中載入公鑰約 600 µs。容量見 Decision §5。
  - Mitigation: 調低規劃值並以副本數補足。產品標準 P99 < 50ms、≥ 100 RPS 不變；300 RPS 時簽章 P50 在本機由約 1.6ms 增為約 2.4ms，在 GitHub 上最高 4.14ms，CI 上限另由 ADR-056 調整。
- RFC 9421 附錄 B 沒有 P-384 的測試向量。
  - Mitigation: signature base 的組成與曲線無關，繼續用 RFC 向量驗證；簽章本身由 .NET 與 Node 兩個獨立實作互驗。
- 開發與測試環境既有的 P-256 簽章金鑰立即失效。
  - Mitigation: 尚無正式環境；重新建立金鑰即可，寫進 commit 說明。
- 只能簽 ES256 的 IdP 無法使用。
  - Mitigation: 維運手冊寫明支援的演算法與錯誤現象。

---

## Alternatives Considered

### Alternative A: P-256 與 P-384 並存，再逐步汰換

Rejected. 沒有既有使用方，並存只會多出一段接受弱曲線的時間，以及兩套測試與兩種驗章時間。

### Alternative B: 維持 P-256，等攻擊細節公開

Rejected. 上線後的轉換成本遠高於現在，而且依 OWASP Cheat Sheet 檢視時會被列為缺失。

### Alternative C: 改用 Ed25519

Rejected. OWASP 同時停止建議 EdDSA，Valsorda 也認為同級的 Curve25519 可能受影響。

### Alternative D: 直接採用 ML-DSA

Rejected. ML-DSA-65 的簽章超過目前的欄位上限，使用方與瀏覽器的支援也還要逐一確認。

### Alternative E: 快取載入後的公鑰

Rejected. 可省下約 600 µs，但物件不保證能跨執行緒共用，要處理記憶體上限，而且快取命中與否會改變回應時間，可能透露金鑰是否存在。目前沒有流量需要這個容量；需要時另開 ADR。

### Alternative F: 同時停用 RS256

Rejected. 理由見 Rationale；實際 IdP 確定後可另行收緊。

---

## Implementation Rules

1. 請求簽章只接受 `ecdsa-p384-sha384`；P-256 公鑰在建立與輪替時都拒絕，且不得提供重新開啟的設定。
2. 後端的曲線、長度、雜湊與演算法名稱只在 `SignaturePublicKey` 定義。
3. 假公鑰必須與接受的演算法同曲線，並有測試證明它能完成一次成功的驗章。
4. API 與管理介面都必須拒絕 ES256 簽發的權杖，各有一條反例測試；API 還必須拒絕以 P-256 金鑰簽章、標頭卻宣稱其他演算法的權杖。
5. signature base 以 RFC 9421 附錄 B 的向量驗證；P-384 簽章以至少兩個獨立實作互驗。
6. 合併前必須有新的壓測結果；放寬任何效能門檻都要另開 ADR 並附數據。
7. **驗收**：

   ```bash
   git --no-pager grep -n -E 'ecdsa-p256-sha256|SecurityAlgorithms\.EcdsaSha256|nistP256|prime256v1' -- backend/src frontend/app frontend/server frontend/shared samples/request-signing/csharp/Client samples/request-signing/node/client.mjs samples/request-signing/README.md perf docs/design docs/sop README.md
   # 預期 0 命中
   ```

8. 任何提案修改 1–7，必須先開新 ADR。

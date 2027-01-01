# 上線預設值：金鑰效期縮短，安全事件保留一年

> Lead-in：上線前逐項檢視預設值。金鑰最長效期原本是 365 天，安全事件只留 185 天。本 ADR 調整這兩類的預設值，平台管理員仍可在後台改。

---

## Status

Accepted (2027-01-01)

- 裁決依據：使用者 2027-01-01 逐題核准。
- 修改：ADR-044 的金鑰最長效期預設值；ADR-046 §1 的安全事件保留天數預設值。可設範圍與其餘規則不變。
- 同步項目：`docs/operations.md`、`docs/standards/README.md`、`docs/standards/personal-data.md`、`docs/sop/README.md`、`docs/sop/sop-01-first-deployment.md`、`docs/sop/sop-12-routine-maintenance.md`、`docs/sop/sop-13-api-consumer-onboarding.md`、`docs/api/`、`docs/adr/README.md`，以及 ADR-044、046 的 Status 註記。

---

## Context

金鑰外洩常常沒有人發現，到期日是最後一道防線。365 天的上限代表被盜用的金鑰最長可用一年。

入侵也常在數個月後才被發現，185 天的安全事件可能不夠往回查。PCI DSS 10.5.1 要求日誌至少保留 12 個月。

---

## Decision

### 1. 新的預設值

| 平台設定 | 原本 | 現在 | 可設範圍（不變） |
|---|---|---|---|
| `maxKeyValidityDaysProduction` | 365 | 180 | 1–365 |
| `maxKeyValidityDaysSandbox` | 365 | 90 | 1–365 |
| `securityEventRetentionDays` | 185 | 365 | 7–365 |

其他平台設定的預設值不變。

### 2. 只影響沒有存過平台設定的環境

存過設定的環境維持原值。已發出的金鑰不受影響；輪替沿用原到期日。

---

## Rationale

### 為什麼不依憑證類型分開

簽章金鑰的風險較低，但系統的上限只分環境。180 天是兩種金鑰之間的折衷，不必為此增加設定。

### 為什麼不是 90 天

使用方要先有自動更換的流程，否則容易因為忘記而中斷服務。需要更嚴的公司可以自行調低。

---

## Consequences

### Positive

- 外洩而沒被發現的金鑰，可用時間至少縮短一半。
- 安全事件可往回查一年。

### Negative / Trade-offs

- 使用方每半年要更換一次正式環境的金鑰。
  - Mitigation: 到期前 30 天與 7 天通知；新舊金鑰可以並存；平台管理員可以調高上限。
- 安全事件占用的空間與留存的個資約為原本的兩倍。
  - Mitigation: 空間不足時在後台調低。

---

## Alternatives Considered

### Alternative A: 維持 365 天，由各公司自行調低

Rejected. 多數環境不會改預設值，預設就應該是建議的做法。

---

## Implementation Rules

1. 預設值只在 `PlatformSettings.Defaults` 定義一次，文件與介面的說明要與它相同。
2. 調整預設值不得改動已儲存的設定。
3. 任何提案修改 1–2 或 Decision §1 的值，必須先開新 ADR。

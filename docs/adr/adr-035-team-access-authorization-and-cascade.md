# Team Access 餘題定案：團隊管理者授權、scope 歸屬、級聯撤銷

> Lead-in：ADR-027 只裁決了 Team Access 的 BC 形態與 grant 驗證契約。`docs/design/discovery/role-management/adr-topics.md` 的題 2、3、4 與 `open-questions.md` 的 OQ1、OQ2、OQ5、OQ7 仍未決，擋住實作。本 ADR 一次定案，並解除該能力的場景凍結。

---

## Status

Accepted (2026-12-23)

- 修訂 `docs/adr/adr-027-team-access-bc-and-sharedkernel-contract.md` §5 與 Implementation Rule 4 的適用範圍（見 §3）；其餘不變。
- 2026-12-24 由 ADR-039 取代兩點：收回 scope 擁有權改為停用（§6）；租戶暫停期間其金鑰驗證失敗（§5）。
- 2026-12-23 修訂：新增 §6（scope 需核可、擁有者可轉移與收回），取代 §3「只有 PlatformAdmin 能指派擁有者」的單向指派與 §5 中對應的範圍。
- 依 `docs/adr/adr-030-discovery-freeze-scoped-lift.md` §4 解除 Team Access 場景凍結；場景須能指回 discovery 事實 R1–R13、裁決 H1–H6 或本 ADR。

同步項目：`docs/design/api-spec.md`（新章節與對照表）、`docs/design/design-doc.md` §3 Context Map 與 Q6、`docs/detailed-design/team-access.md`（新）、`docs/design/discovery/role-management/{adr-topics,open-questions}.md` 銷案。

裁決依據：使用者 2026-12-22 以 /goal 指示「完成本專案開發，功能或需求問題依最佳實務自行處理」，委派協調者裁決。

---

## Context

### 現況

- H4 已裁決「僅團隊管理者能申請與核准」，但現行授權只看 JWT role claim；「某人是某團隊的管理者」是關係，不在 token 裡。
- R8 要求 scope 由各團隊擁有，而 `ScopeRegistryEntry` 目前只有名稱，由設定檔在啟動時登錄（`ScopeRegistry:Scopes`）。
- ADR-027 Rule 4 規定上線後新建金鑰一律帶 `GrantId`。照字面執行，所有沒有團隊概念的租戶都會立刻無法建立金鑰。
- H3 裁決級聯撤銷，discovery 傾向走 outbox 事件；但 R12 指出收回只因資安事件發生。

---

## Decision

### 1. 團隊管理者由 Handler guard 判定，不新增 JWT 角色

`Team` 保存管理者名單，值為 JWT `sub`。端點 policy 只做粗篩，Handler 以 `Actor.Id` 比對名單，不符回 `FORBIDDEN`。

| 操作 | 誰可以 |
|---|---|
| 註冊團隊、設定管理者 | TenantAdmin、PlatformAdmin |
| 註冊自己團隊的 scope | 該團隊管理者 |
| 申請、申請修改 | 使用方團隊管理者 |
| 核准、拒絕 | 提供方團隊管理者 |
| 收回 | 提供方團隊管理者、SecurityAdmin、PlatformAdmin |
| 在 grant 下建立金鑰 | 沿用既有建立金鑰規則（OQ2） |

TenantAdmin 不能代替團隊核准；需要時先把人加入名單，留下稽核。

### 2. 授權狀態機

```text
Requested ─approve→ Active ─revoke→ Revoked
    └─reject→ Rejected
Active 期間可掛一筆待審修改（PendingScopes），核准後取代 Scopes，拒絕後清除
```

- 同一對團隊同時只能有一筆 Requested 或 Active；Rejected 保留紀錄，可重新申請（OQ1）。
- 拒絕與收回必須附原因。
- 團隊與 Consumer 1:1；不能向自己申請。

### 3. scope 有無擁有者，決定要不要 grant

- `ScopeRegistryEntry` 增加可空的 `OwnerTeamId`。名稱仍是全域唯一。
- 無擁有者的 scope（設定檔登錄者）維持現行行為，不需要 grant。
- 金鑰要求的 scope 只要有一個屬於別的團隊，就必須帶 `grantId`，且所有 scope 都在該 grant 內；自己團隊的 scope 不需要 grant。
- 既有無主 scope 只有 PlatformAdmin 能指派擁有者。已發出的金鑰不受影響，下次輪替時依新規則檢查。

### 4. 收回與級聯撤銷在同一交易完成

```csharp
// SharedKernel/Contracts/IGrantedKeyRevoker.cs — KeyLifecycle 實作
Task RevokeByGrantAsync(Guid grantId, string tenantId, string reason, Actor actor, CancellationToken cancel = default);
```

grant 轉 Revoked 與其下所有非終態金鑰的撤銷一次提交；`AccessGrantRevoked` 與各把 `KeyRevoked` 事件照常進 outbox。建立與輪替金鑰時以同一把 grant advisory lock 序列化，避免收回當下又長出新金鑰。

### 5. 不在本 ADR 範圍

通知機制（OQ3）、移除 scope、定期審查、租戶暫停的級聯（design-doc Q8 維持不級聯）。

### 6. scope 需平台核可，擁有者可轉移與收回（2026-12-23 修訂）

修訂原因：scope 名稱全域唯一，資源服務可能只比對名稱。團隊自行註冊立即生效，等於任何租戶都能搶先註冊別人服務在用的名稱，並成為該名稱的授權者（跨租戶搶註）；而擁有者一經指定不變，註冊錯誤也無法更正。

- scope 有狀態 `Approved`、`Pending`。既有列與設定檔登錄者為 `Approved`；團隊新註冊者為 `Pending`。`Pending` 不可用於金鑰與授權，不出現在 `GET /api/v1/scopes`。
- PlatformAdmin 核可或拒絕 `Pending` scope。拒絕會刪除該列，名稱可再註冊。
- PlatformAdmin 可指派、轉移擁有者，或收回為無主。仍有 Active 授權包含該 scope 時不可轉移或收回；會使非終態金鑰無法照原樣輪替時，需以 `force` 明示確認。
- 核准授權與核准修改時重新確認 scope 仍屬提供方，且與擁有者變更序列化。
- 設定檔的名稱已被團隊擁有或待核可時，啟動記 Error 日誌、不改資料、不阻擋啟動。

---

## Rationale

### 為什麼不把團隊管理者做成 JWT 角色

身分系統不知道本系統的團隊。放進 token 會讓名單變更要等 token 過期才生效。

### 為什麼級聯不走事件

收回只在資安事件發生，最終一致代表被盜用的金鑰在投遞期間仍可通過驗證。這與 design-doc ADR-06 對鎖定命令的理由相同，而且兩邊同庫，沒有分散式交易成本。

### 為什麼不照字面要求所有新金鑰帶 grant

grant 表達的是「別的團隊同意你用它的 API」。沒有擁有者的 scope 沒有人可以同意。

---

## Consequences

### Positive

- 跨團隊存取有明確的申請、核准與收回，且全程進稽核。
- 不使用團隊的租戶完全不受影響，可逐步採用。

### Negative / Trade-offs

- 團隊沒有管理者在職時無法核准。
  - Mitigation: TenantAdmin 可隨時更新名單；名單不得為空。
- 一把金鑰只能掛一個 grant，跨兩個提供方要兩把金鑰。
  - Mitigation: 這讓收回的影響範圍清楚；符合 R8 由提供方各自發鑰的現況。
- 大型 grant 收回時交易較長。
  - Mitigation: 每個 Consumer 與環境最多 10 把 Active 金鑰，單一 grant 只屬於一個使用方，數量有上界。

---

## Alternatives Considered

### Alternative A: 新增 TeamAdmin JWT 角色

Rejected. 見 Rationale；也無法表達「哪一個團隊」。

### Alternative B: 級聯經 outbox 事件

Rejected. 資安情境不接受投遞延遲。

### Alternative C: 所有新金鑰強制帶 grant

Rejected. 會讓沒有團隊概念的租戶立即停擺。

### Alternative D: scope 名稱改為每租戶各自一份

Rejected. Gateway 以名稱比對 `requestedScope`，同名異義會讓驗證結果取決於租戶上下文。

---

## Implementation Rules

1. 管理者判定只在 Handler，以 `Actor.Id` 比對 `Team` 名單；名單至少一人。
2. grant 失敗碼沿用 ADR-027 §3 三個，不另增。
3. 收回與級聯撤銷同一交易；建立、輪替、收回共用 grant advisory lock。
4. 所有 Team Access 事件都有稽核對照。
5. 任何提案修改 1–4，必須先開新 ADR。

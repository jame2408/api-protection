# Team Access — Per-BC Detailed Design

> Supporting Subdomain。管理團隊、scope 歸屬與跨團隊授權。裁決依據 `docs/adr/adr-027-team-access-bc-and-sharedkernel-contract.md` 與 `docs/adr/adr-035-team-access-authorization-and-cascade.md`；事實來源 `docs/design/discovery/role-management/`。

---

## 1. Aggregate Root: Team

```
Team { teamId, tenantId, name, consumerId, adminSubjects[], createdAt }
```

`adminSubjects` 是 JWT `sub`。「團隊管理者」＝操作者的 `sub` 在名單內，只在 Handler 判定。

### 1.1 Command

| Command | Actor | Guard | State | Event |
|:--|:--|:--|:--|:--|
| C1 RegisterTeam | TenantAdmin、PlatformAdmin | Tenant／Consumer 有效（I1）；name 1–200 且租戶內唯一（INV-1）；Consumer 尚未屬於任何團隊（INV-2）；名單非空（INV-3） | 建立 | TeamRegistered |
| C2 ChangeAdmins | TenantAdmin、PlatformAdmin | Team 存在；名單非空（INV-3） | 名單整批取代 | TeamAdminsChanged |
| C3 RegisterScope | 該團隊管理者 | Team 存在；格式 `resource:action`（INV-4）；名稱全域唯一（INV-5）；租戶待核可的 scope 未滿 50 個 | 新增 `Pending` scope，擁有者為本團隊 | TeamScopeRegistered |
| C4 AssignScopeOwner | PlatformAdmin | scope 存在且非 `Pending`；新 Team 存在（或 null）；無 Active 授權包含它（INV-9）；受影響金鑰需 `force` | 指派、轉移（→ `Approved`）或收回（→ `Disabled`） | ScopeOwnerChanged |
| ReopenScope（approve 端點） | PlatformAdmin | scope 為 `Disabled` | → `Approved`、無擁有者 | ScopeReopened |
| C12 ApproveScope | PlatformAdmin | scope 存在且為 `Pending` | `Approved` | ScopeApproved（含 requiresSignature） |
| C13 RejectScope | PlatformAdmin | scope 存在且為 `Pending`；reason 必填 | 刪除，名稱可再註冊 | ScopeRejected |

scope 事件掛在擁有團隊上（收回為無主時掛原擁有者），租戶取自該團隊；稽核的 resourceType 為 `Scope`。

名單每項 1–200 字，最多 50 人，重複值只留一筆。

### 1.2 不變條件

| # | 不變條件 |
|:--|:--|
| INV-1 | 團隊名稱在租戶內唯一 |
| INV-2 | 團隊與 Consumer 1:1 |
| INV-3 | 管理者名單至少一人 |
| INV-4 | 新註冊的 scope 名稱為 `resource:action`，兩段各為小寫英數、`-`、`_`、`.`，全長最多 200（不回溯套用設定檔登錄者） |
| INV-5 | scope 名稱全域唯一；`Pending` scope 不可用於金鑰與授權 |
| INV-9 | Active 授權包含的 scope 不可轉移或收回；核准授權與修改時 scope 仍須屬於提供方，兩者以同一把 advisory lock 序列化 |

---

## 2. Aggregate Root: AccessGrant

```
AccessGrant { grantId, tenantId, providerTeamId, consumerTeamId, consumerId,
              scopes[], pendingScopes[]?, status, justification, decisionReason?, createdAt, updatedAt }
```

```text
Requested ─approve→ Active ─revoke→ Revoked
    └─reject→ Rejected
Active 期間可掛一筆待審修改（pendingScopes），核准後取代 scopes，拒絕後清除
```

### 2.1 Command

| Command | Actor | Guard | State | Event |
|:--|:--|:--|:--|:--|
| C5 RequestAccess | 使用方團隊管理者 | 兩團隊存在且不同；justification 1–1000；scopes 1–100 且全屬提供方；該對團隊沒有 Requested／Active（INV-6） | Requested | AccessRequested |
| C6 Approve | 提供方團隊管理者 | status = Requested | Active | AccessApproved |
| C7 Reject | 提供方團隊管理者 | status = Requested；reason 必填 | Rejected | AccessRejected |
| C8 RequestAmendment | 使用方團隊管理者 | status = Active；沒有待審修改；新集合全屬提供方且與現況不同 | pendingScopes | AccessGrantAmendmentRequested |
| C9 ApproveAmendment | 提供方團隊管理者 | 有待審修改 | scopes ← pendingScopes | AccessGrantAmended |
| C10 RejectAmendment | 提供方團隊管理者 | 有待審修改；reason 必填 | 清除 pendingScopes | AccessGrantAmendmentRejected |
| C11 Revoke | 提供方團隊管理者、SecurityAdmin、PlatformAdmin | status = Active；reason 必填 | Revoked，並撤銷其下所有非終態金鑰 | AccessGrantRevoked（另有各把 KeyRevoked） |

C11 只撤銷掛著該 `grantId` 的金鑰；沒有 `grantId` 的存量金鑰（scope 指派擁有者之前發出者）不受影響（處置見 `docs/operations.md`）。

`scopes` 是整批集合（不是增量）。修改不回寫既有金鑰（快照語意）；金鑰下次輪替時依當下的 grant 檢查。

### 2.2 不變條件

| # | 不變條件 |
|:--|:--|
| INV-6 | 同一對（提供方、使用方）同時最多一筆 Requested 或 Active（資料庫部分唯一索引） |
| INV-7 | 拒絕與收回必附原因 |
| INV-8 | 收回與級聯撤銷同一交易；建立、輪替、收回以同一把 grant advisory lock 序列化。收回與金鑰的其他寫入相撞時重讀重試，共 3 次，仍失敗回 409 `CONFLICT` |

---

## 3. 金鑰建立與輪替（KeyLifecycle 側）

```
foreign := 要求的 scope 中，擁有者非空且不是本 Consumer 所屬團隊者
grantId 有值            → IAccessGrantValidator：所有 scope 都須在 grant 內
grantId 無值且 foreign  → SCOPE_NOT_GRANTED
其他                    → 不需要 grant
```

- 輪替未給 `grantId` 時沿用原金鑰的。
- 驗證失敗碼只有 `GRANT_NOT_FOUND`（不存在、他租戶或他 Consumer 的 grant）、`GRANT_NOT_ACTIVE`、`SCOPE_NOT_GRANTED`。

---

## 4. 跨 BC 契約（SharedKernel/Contracts）

| 契約 | 實作方 | 使用方 |
|:--|:--|:--|
| `IAccessGrantValidator` | Team Access | KeyLifecycle |
| `ITeamDirectory`（Consumer → Team） | Team Access | KeyLifecycle |
| `IScopeCatalog`（登錄、核可、拒絕、指派、列出、查擁有者、計算受影響金鑰） | KeyLifecycle | Team Access |
| `IGrantedKeyRevoker` | KeyLifecycle | Team Access |

`IScopeCatalog` 與 `IGrantedKeyRevoker` 的變更由呼叫端的 unit of work 一起提交。

---

## 5. Repository

```
ITeamRepository        Add / GetById(teamId, tenantId?) / GetByConsumer / ExistsName / ListAll(tenantId) / List(page) / Save
IAccessGrantRepository Add / GetById / ExistsOpen(provider, consumer) / List(filter, page) / InGrantScope(grantId, action) / Save
```

---

## 6. 可見性

| 資料 | 可見範圍 |
|:--|:--|
| 團隊 id、名稱 | 同租戶任何角色、SecurityAdmin |
| 團隊的 consumerId | 本團隊（管理者或所屬 Consumer）、TenantAdmin、PlatformAdmin、SecurityAdmin |
| 管理者名單 | 本團隊管理者、TenantAdmin、PlatformAdmin、SecurityAdmin |
| scope 清單 | 同租戶任何角色、SecurityAdmin |
| 全平台 scope 登錄（含待核可與無主） | PlatformAdmin、SecurityAdmin |
| 授權 | TenantAdmin、PlatformAdmin、SecurityAdmin 全部；其他只看自己管理或所屬 Consumer 的團隊相關者 |

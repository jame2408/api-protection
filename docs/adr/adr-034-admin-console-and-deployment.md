# 管理介面與部署形態：Nuxt BFF、補充查詢端點、容器化與 K8s

> Lead-in：ADR-001 選定 Nuxt 4 作管理介面、Kubernetes 作部署，但兩者都沒有落地。本 ADR 裁決介面如何認證與呼叫 API、為它補哪些查詢端點，以及服務如何打包與部署。

---

## Status

Accepted (2026-12-23)

同步項目：`docs/design/api-spec.md` 補 §2 所列三個端點與 §5 對照表；`docs/adr/adr-002-project-structure.md` §3 結構圖加列 `frontend/` 與 `deploy/`；`README.md`、`docs/operations.md`、`docs/verification-matrix.md`（前端 CI job）。

裁決依據：使用者 2026-12-22 以 /goal 指示「完成本專案開發，過程都自己決策」，委派協調者裁決。

---

## Context

### 現況

- `docs/adr/adr-001-tech-stack.md` §1 列出「Frontend：Nuxt.js + TypeScript 4，管理介面」與「Deployment：Kubernetes」，repo 內兩者皆無。
- `docs/design/prd.md` §7.1 與 §8 描述了儀表板、開發者入口與管理後台，但沒有畫面規格。
- PRD §8.2 要求「管理員能搜尋、過濾所有金鑰」，但 `docs/design/api-spec.md` 只能逐 Consumer 列出金鑰，也無法列出租戶或可用的 scope。
- API 以 JWT 認證（ADR-024），本系統不簽發 token，也沒有登入端點。

---

## Decision

### 1. 介面採 BFF：token 不進瀏覽器腳本

`frontend/` 是 Nuxt 4 應用。瀏覽器只與 Nuxt 伺服器溝通，由伺服器端路由轉呼叫 API。

```text
瀏覽器 ──(httpOnly cookie)──> Nuxt server route ──(Bearer JWT)──> API
```

- 登入方式是貼上由 IdP 簽發的 JWT；伺服器以加密的 httpOnly、SameSite=Strict cookie 保存，效期不超過 token 的 `exp`。
- 不自建帳號密碼。接上 OIDC 時只需替換登入頁與 session 建立處。
- 介面依角色隱藏操作只是體驗；授權一律由 API 判定。
- 狀態變更請求檢查 `Origin`，防 CSRF。

### 2. 補三個唯讀端點

| 端點 | 角色 | 用途 |
|---|---|---|
| `GET /api/v1/admin/tenants` | PlatformAdmin、SecurityAdmin | 列出租戶（`status`、`name` 篩選，分頁） |
| `GET /api/v1/tenants/{tenantId}/keys` | TenantAdmin、SecurityAdmin、PlatformAdmin | 跨 Consumer 搜尋金鑰（`status`、`environment`、`consumerId`、`name`、`expiresBefore`、`unusedSince`，分頁） |
| `GET /api/v1/scopes` | 所有人為角色 | 建立金鑰表單的選項 |

SecurityAdmin 另可讀取金鑰詳情、存取策略與 Consumer（列表與單筆）：它能暫停、撤銷、解鎖金鑰，調查時必須看得到內容；寫入權限不變。

### 3. 容器與部署

- API 與前端各一個多階段建置的 image，非 root、唯讀根檔案系統。
- 資料庫 migration 以獨立 image／Job 執行，使用自己的帳號；API 啟動時不自動遷移。
- `deploy/k8s/` 以 Kustomize 提供 base 與 `overlays/example`。相依的 PostgreSQL、RabbitMQ、Redis 視為外部服務，不在清單內。機密只以 Secret 名稱引用，repo 不放值。
- API 提供 `/health/live`（行程存活）與 `/health/ready`（資料庫可用）。RabbitMQ 與 Redis 不可用時驗證仍能服務，因此不影響 ready。
- 稽核的來源位址：經管理介面與 Ingress 時，連線端是代理。`ForwardedHeaders:KnownNetworks`（CIDR 陣列）有值時，才對來自這些網段的連線採用 `X-Forwarded-For`，回推跳數由 `ForwardedHeaders:ForwardLimit` 決定（1–5，預設 1；2026-12-23 由固定兩跳改為可設定）；預設不信任任何代理（含 loopback），設定值不合法時啟動失敗。validate-key 的 IP 白名單用請求 body 的 `sourceIp`，不受影響。

### 4. 不在本 ADR 範圍

OIDC 整合、Ingress 與憑證、CI 自動部署、Service Owner 的方案（Plans）管理。

---

## Rationale

### 為什麼 BFF 而不是瀏覽器直呼 API

管理 token 權限極大。放在瀏覽器腳本可讀處，一個 XSS 就等於交出整個租戶；BFF 也免去在 API 開 CORS。

### 為什麼貼上 JWT 而不是自建登入

本系統不是身分提供者。自建密碼登入會多出一套要保護的憑證，而且遲早被 IdP 取代。

### 為什麼 ready 不檢查 RabbitMQ 與 Redis

事件先落 outbox、遙測可丟失。把它們列入 ready，會讓一次 broker 故障把所有驗證流量一起斷掉。

---

## Consequences

### Positive

- ADR-001 的兩項選型兌現；PRD §7.1、§8 有可用介面。
- 服務可重現地打包與部署。

### Negative / Trade-offs

- 貼 token 登入對一般使用者不友善。
  - Mitigation: 定位為接上 IdP 前的過渡；替換點集中在一處並寫入 README。
- 多一套前端工具鏈與 CI 時間。
  - Mitigation: 前端 job 獨立執行，不拖慢後端 gate。

---

## Alternatives Considered

### Alternative A: 純 SPA 直呼 API

Rejected. token 必須存在瀏覽器腳本可讀處，且 API 要開 CORS。

### Alternative B: 自建帳號密碼登入

Rejected. 超出系統職責，且增加高價值憑證的保管面。

### Alternative C: 用 Helm 而非 Kustomize

Rejected. 目前只有一組設定差異需求，Kustomize 內建於 kubectl，不需要範本語言。

### Alternative D: API 啟動時自動 migration

Rejected. 多副本會同時遷移，且執行期帳號因此需要 DDL 權限，破壞稽核表的權限分離。

---

## Implementation Rules

1. JWT 不得出現在瀏覽器可讀的儲存、頁面 payload、URL 或日誌。
2. 完整金鑰只在建立與輪替當下顯示一次，不寫入任何前端儲存。
3. 前端不得繞過 API 自行判定授權。
4. `deploy/` 與 image 不得包含任何機密值。
5. 執行期 API 不執行 migration。
6. 任何提案修改 1–5，必須先開新 ADR。

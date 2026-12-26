# api-protection

**多租戶的 API 金鑰管理系統**：發放、驗證、輪替、撤銷 API 金鑰，並留下稽核與異常告警。放在你的 API Gateway 後面，由 Gateway 逐一請求詢問「這把金鑰現在能不能做這件事」。

*Multi-tenant API key management: issuance, validation, rotation, revocation, RFC 9421 request signing, audit and anomaly detection. .NET 10 modular monolith (DDD, BDD) with a Nuxt 4 admin console. Documentation is in Traditional Chinese.*

> **狀態**：功能已完成並通過自動化與本機實測，尚未有正式環境的使用紀錄。採用前請完成[上線檢查表](docs/sop/README.md#上線檢查表)。

## 架構

```mermaid
flowchart TB
    client["API 使用方"]
    staff["管理者（瀏覽器）"]

    subgraph data["資料面：每個 API 請求都經過"]
        gateway["API Gateway ★<br/>放行、限流"]
        backend["業務 API ★"]
        validate["金鑰驗證<br/>validate-key"]
    end

    subgraph control["控制面：管理金鑰與權限"]
        console["管理介面<br/>Nuxt 4"]
        manage["管理 API<br/>租戶、金鑰、團隊、稽核"]
        jobs["背景工作<br/>到期、偵測、告警"]
    end

    pg[("PostgreSQL<br/>金鑰雜湊、稽核")]
    mq[["RabbitMQ<br/>領域事件"]]

    client -->|"金鑰或 RFC 9421 簽章"| gateway
    gateway -->|"1. 這把金鑰可以嗎"| validate
    gateway -->|"2. 可以才轉發"| backend
    staff -->|"以公司 IdP 登入"| console
    console --> manage
    validate --> pg
    manage --> pg
    jobs --> pg
    pg --> mq
```

★ 不在本 repo，由你提供（Gateway 只有[參考實作](samples/request-signing/README.md)）。金鑰驗證、管理 API 與背景工作是同一個 .NET 10 服務，可以多副本執行。
撤銷、鎖定等事件經 RabbitMQ 送出，Gateway 訂閱後清除自己的快取；另以 Redis 累計用量供偵測使用，告警以 webhook 通知。

## 保護什麼，不保護什麼

| 本系統負責 | 必須由別人負責 |
|:--|:--|
| 只存金鑰的 HMAC 雜湊；完整金鑰只顯示一次 | **Gateway**：真的擋下請求、執行每把金鑰的限流、驗證不到時拒絕 |
| 驗證狀態、到期、權限範圍與 IP 白名單 | **Gateway**：收到撤銷事件時清除自己的快取 |
| 請求簽章與防重送（RFC 9421、9530），系統只存公鑰 | **Gateway**：自行計算內容雜湊、使用固定的對外主機名稱 |
| 撤銷、鎖定、登出在每個副本立即生效 | **IdP**：帳號、多因素驗證、離職停用 |
| 租戶隔離、角色權限、不可竄改的稽核 | **平台**：TLS、網路隔離、資料庫擁有者的權限、機密保管 |
| 異常偵測、自動鎖定、告警 | **業務 API**：資料層級的授權（這筆訂單是不是他的） |

攻擊情境見 [PRD 的威脅模型](docs/design/prd.md)。發現漏洞請依 [SECURITY.md](SECURITY.md) 私下回報。

## 從哪裡開始看

| 我想… | 看這裡 |
|:--|:--|
| 在本機跑起來 | [本機開發](#本機開發) |
| 部署到正式環境 | [SOP-01 首次部署](docs/sop/sop-01-first-deployment.md)、[全部 SOP](docs/sop/README.md) |
| 讓 Gateway 串接 | [SOP-04](docs/sop/sop-04-gateway-integration.md)、[參考 Gateway](samples/request-signing/README.md) |
| 申請並使用金鑰 | [SOP-13](docs/sop/sop-13-api-consumer-onboarding.md) |
| 查 API 契約 | [API 規格](docs/design/api-spec.md) |
| 了解設定與維運 | [維運手冊](docs/operations.md)、[效能與容量](docs/performance.md) |
| 確認符合哪些資安規範、存了哪些個資 | [規範符合性對照](docs/standards/README.md)、[個資清冊](docs/standards/personal-data.md)、[密碼學清冊](docs/standards/cryptography.md) |
| 了解設計與取捨 | [設計文件](docs/design/design-doc.md)、[架構決策紀錄](docs/adr/README.md) |
| 了解開發流程 | [文件導覽](docs/README.md)、[`tasks/`](tasks/README.md)（開發過程紀錄，不是產品文件） |

## 本機開發

需要 .NET SDK（版本見 `global.json`）與 Docker。以下指令都在 repo 根目錄執行。

### 啟動相依服務

`docker-compose.yml` 預設只起 PostgreSQL、RabbitMQ、Redis，埠只綁 `127.0.0.1`，密碼是公開的開發值。

要一次起整套（migration、API、管理介面），用 `app` profile，然後開 <http://localhost:3000>，貼上 `bash scripts/dev-jwt.sh PlatformAdmin` 產生的 token 登入：

```bash
docker compose --profile app up -d --build
```

要改用 OIDC（本機 Keycloak）登入，改用 `oidc` profile，見 `docs/operations.md`「身分提供者（OIDC）」。

部署到 Kubernetes 見 `docs/operations.md` 與 `deploy/k8s/`。以下是只起相依服務、API 在本機執行的做法。

```bash
docker compose up -d --wait
```

預設埠（5432／5672／15672／6379）被占用時，以 `DEV_POSTGRES_PORT`、`DEV_RABBITMQ_PORT`、`DEV_RABBITMQ_UI_PORT`、`DEV_REDIS_PORT` 換埠，並同步覆寫下表對應的設定鍵。

### 必要設定

下表前五項為必填；任何一項格式錯誤，或必填的缺漏，服務都拒絕啟動（`Jwt:SigningKey` 在接 IdP 時改為 `Jwt:Authority`＋`Jwt:Audience`，兩種互斥）。環境變數以 `__` 取代 `:`。

| 鍵 | 格式 | 開發環境 |
|:---|:-----|:---------|
| `ConnectionStrings:Default` | PostgreSQL 連線字串（需含 Host） | 需自行提供密碼（下方指令） |
| `Redis:ConnectionString` | Redis 連線設定字串 | `appsettings.Development.json` 已含 |
| `RabbitMq:Host` | amqp URI | 同上 |
| `ApiKeyHashing:Pepper` | Base64，解碼後至少 32 bytes | 同上（僅供開發） |
| `Jwt:SigningKey` | Base64，解碼後至少 32 bytes | 同上（僅供開發） |
| `ScopeRegistry:Scopes` | 字串陣列，每項去空白後 1 至 200 字元；選填 | 同上（範例值） |
| `ScopeRegistry:RequireSignatureByDefault` | 布林；新寫入的設定檔 scope 是否需要請求簽章，預設 `true` | 同上（`false`） |
| `SignatureValidation:AllowedAuthorities` | 字串陣列；有值時簽章請求只接受這些主機名稱（不含 `https://` 與路徑）；選填，非開發環境未設定時啟動會警告 | 未設定 |

`Notifications:WebhookUrl` 為選填，見 `docs/operations.md`。更換 pepper 期間另設 `ApiKeyHashing:PreviousPepper`，新舊同時有效，既有金鑰不會一起失效；步驟見 `docs/sop/sop-05-secrets-and-pepper.md`。

### 套用 migration 並啟動

```bash
export ConnectionStrings__Default="Host=localhost;Database=apikeymgmt_dev;Username=postgres;Password=dev-only-password"
export ASPNETCORE_ENVIRONMENT=Development

dotnet tool restore
dotnet ef database update --project backend/src/Infrastructure --startup-project backend/src/Host
dotnet run --project backend/src/Host
```

服務位於 `http://localhost:5258`。連線字串也可改用 `dotnet user-secrets set "ConnectionStrings:Default" "<連線字串>" --project backend/src/Host` 保存。

### 開發用 JWT

`scripts/dev-jwt.sh` 以 `appsettings.Development.json` 的 `Jwt:SigningKey` 簽發一小時有效的 token：

```bash
bash scripts/dev-jwt.sh PlatformAdmin
bash scripts/dev-jwt.sh TenantAdmin <tenantId>
bash scripts/dev-jwt.sh Consumer <tenantId> <consumerId>
bash scripts/dev-jwt.sh KeyValidator    # validate-key 的呼叫端（Gateway）
bash scripts/dev-jwt.sh SecurityAdmin
# 在管理介面登出後，用過的 token 就不能再用，要重新產生。
```

### Scope 登錄

建立金鑰時 scope 必須已在 Scope Registry。服務啟動時把 `ScopeRegistry:Scopes` 內尚未存在的項目寫進去（所有環境皆同；只新增、不刪除，需先套用 migration）。開發環境在 `appsettings.Development.json` 給了 `orders:read`、`orders:write`、`payments:read`。

這些是平台核可、無擁有者的 scope。團隊也能自行註冊（`POST …/teams/{teamId}/scopes`），狀態為 `Pending`，經 PlatformAdmin 核可後才能用於金鑰與授權；核可、拒絕與擁有者的指派、轉移、收回走 `/api/v1/admin/scopes`（`docs/adr/adr-035-team-access-authorization-and-cascade.md` §6、`docs/design/api-spec.md` §3.6）。

### 請求簽章

需要更強保護的 API（對外或含個資）使用簽章金鑰：使用方持有私鑰，系統只存公鑰，請求以 RFC 9421 簽署（ADR-037）。是否強制由 scope 決定；開發環境的範例 scope 不需要簽章。契約見 `docs/design/api-spec.md` §4.1，設定見 `docs/operations.md`「請求簽章」。

### 走一遍主流程

| 步驟 | 端點 | 角色 |
|:-----|:-----|:-----|
| 建立租戶 `{"name"}` | `POST /api/v1/admin/tenants` | PlatformAdmin |
| 註冊 consumer `{"name"}` | `POST /api/v1/tenants/{tenantId}/consumers` | TenantAdmin |
| 建立金鑰 `{"name","environment","scopes","expiresAt"}` | `POST /api/v1/tenants/{tenantId}/consumers/{consumerId}/keys` | TenantAdmin |
| 驗證 `{"apiKey","sourceIp","requestedScope"}` | `POST /api/internal/v1/validate-key` | KeyValidator |
| 撤銷 `{"reason"}` | `POST /api/v1/tenants/{tenantId}/keys/{keyId}/revoke` | TenantAdmin |
| 查稽核紀錄 | `GET /api/v1/tenants/{tenantId}/audit-logs` | TenantAdmin |

完整金鑰只在建立回應的 `rawKey` 出現一次。稽核紀錄經 outbox 與 RabbitMQ 非同步寫入，幾秒後才查得到。

結束後 `docker compose down`（加 `-v` 一併清除資料）。

## 管理介面

`frontend/` 是 Nuxt 4 應用（docs/adr/adr-034-admin-console-and-deployment.md）。瀏覽器只與 Nuxt 伺服器溝通，由伺服器端依允許清單轉呼叫 API；JWT 放在加密的 httpOnly cookie，瀏覽器腳本讀不到。

cookie 合計上限約 7,000 字元（常見代理的單行標頭上限為 8k）：超過時先捨棄 id_token（登出仍有效，但 IdP 可能多問一次是否登出），仍超過則拒絕登入，需請 IdP 管理員減少 token 內的宣告（例如群組清單）。Set-Cookie 也會接近這個大小，前面的反向代理要放得下這麼大的回應標頭（見 `docs/operations.md`「Ingress 需求」）。本站接收的請求本文上限 64 KiB。需要 Node 24（`frontend/.nvmrc`，26 也可執行）。

```bash
cd frontend
npm ci
NUXT_API_BASE_URL=http://localhost:5258 \
NUXT_SESSION_PASSWORD=dev-only-session-password-change-me-000 \
npm run dev
```

開啟 `http://localhost:3000`，貼上 JWT 登入（開發用 token 見上方「開發用 JWT」；系統帳號的角色不能登入介面）。

| 環境變數 | 說明 |
|:---|:---|
| `NUXT_API_BASE_URL` | 必填。伺服器端呼叫 API 的位址 |
| `NUXT_SESSION_PASSWORD` | 必填，至少 32 字元。工作階段 cookie 的加密金鑰；多副本需相同，更換即全部登出 |
| `NUXT_COOKIE_SECURE` | 選填。建置版本預設 `true`（cookie 僅經 HTTPS 傳送，瀏覽器把 `localhost` 視為安全來源）；只有在非 localhost 的純 HTTP 環境測試時才設 `false`。`true` 時 cookie 名稱帶 `__Host-` 前綴、path 為 `/` |

BFF 轉呼叫時把連線對端位址附加到 `X-Forwarded-For`；是否採信由 API 依受信任代理判定。

建置版本缺少必填變數時拒絕啟動，健康檢查為 `GET /api/health`。前面若有反向代理，必須保留 `Host`，否則狀態變更請求會因 `Origin` 不符被拒。

貼 JWT 登入供開發與沒有 IdP 的環境使用。設定 `NUXT_OIDC_ISSUER` 後改走授權碼＋PKCE，貼 token 登入停用（docs/adr/adr-036-oidc-identity-provider.md；設定見 `docs/operations.md`「身分提供者（OIDC）」）。

```bash
npm run lint && npm run typecheck && npm run test
npx playwright install chromium   # 第一次
npm run build && npm run test:e2e # e2e 用內建的假 API，不需要後端
```

請求簽章（docs/adr/adr-037-http-message-signatures.md）：建立金鑰時依所選 scope 決定憑證類型，含需簽章的 scope 只能建立簽章金鑰。公鑰可貼上 P-256 SPKI PEM，或在瀏覽器內產生金鑰對（需 https 或 localhost）；私鑰在送出或關閉對話框前可重新下載，確認已保存後才能送出，不會送到本站或 API，貼上私鑰會就地清除。簽章金鑰輪替必須換新公鑰。「Scope」頁可在核可時決定是否需要簽章（預設需要），事後切換；開啟時若有 Bearer 金鑰受影響會要求再次確認。簽章用戶端範例見 `samples/request-signing/`。

團隊與存取授權：「團隊」頁註冊團隊（管理者名單填 JWT `sub`，每個人的識別碼顯示在頁首、可複製）並登錄 scope；「存取授權」頁申請、審核與收回。建立金鑰時選授權，才能使用別隊的 scope。

團隊登錄的 scope 為「待核可」，PlatformAdmin 在「Scope」頁核可後才能使用；同一頁可拒絕、指派無主 scope、轉移或收回擁有權（SecurityAdmin 唯讀）。轉移或收回會讓既有金鑰無法照原樣輪替時，畫面顯示受影響數量並要求再次確認；生效中授權包含該 scope 時則必須先修改或收回授權。

對真的前後端跑一次完整流程。它會建立租戶、金鑰、團隊與 scope，而稽核與 scope 登錄都不能刪除，所以用一套獨立的環境跑，跑完連資料一起丟掉。埠與開發環境不同，兩者可以同時開著，也不會打錯：

```bash
export DEV_WEB_PORT=3100 DEV_API_PORT=8180 DEV_POSTGRES_PORT=15432 \
  DEV_RABBITMQ_PORT=25672 DEV_RABBITMQ_UI_PORT=25673 DEV_REDIS_PORT=16379
docker compose -p apikeymgmt-e2e -f ../docker-compose.yml --profile app up -d --build --wait &&
  E2E_BASE_URL=http://localhost:3100 E2E_ADMIN_TOKEN="$(bash ../scripts/dev-jwt.sh PlatformAdmin)" npm run test:e2e:live
docker compose -p apikeymgmt-e2e -f ../docker-compose.yml --profile app down -v
unset DEV_WEB_PORT DEV_API_PORT DEV_POSTGRES_PORT DEV_RABBITMQ_PORT DEV_RABBITMQ_UI_PORT DEV_REDIS_PORT
```

`E2E_BASE_URL` 不是本機時拒絕執行（只看網址，經 port-forward 或通道連到遠端時擋不到）；確定要對共用的測試環境跑，加 `E2E_ALLOW_REMOTE=true`，**不要對正式環境跑**。成功跑完時，建立的 scope 會停用，不再出現在可選清單，但租戶等資料會留下。

只需要 PlatformAdmin token：依 `docs/design/api-spec.md` §3.6，它能執行團隊流程的每一步（兩隊的管理者名單都填它的 `sub`），不必另外準備 TenantAdmin token。

## 測試

```bash
dotnet test backend/ApiKeyManagement.slnx     # 單元、架構、BDD 功能測試
bash scripts/ci-checks.sh full                # 完整 gate（CI 分段平行跑同一組檢查）
```

功能測試用 Testcontainers 自起相依服務，不需要上面的 compose，只需要 Docker。

後端套件以 `packages.lock.json` 鎖定，gate、CI 與 image 建置都不接受不一致的鎖定檔。新增或升級套件後重新產生，並和套件變更放在同一個 commit：

```bash
dotnet restore backend/ApiKeyManagement.slnx --force-evaluate
```

### 效能 smoke

量 validate-key 的 P50／P95／P99／RPS（成功、兩種失敗路徑與簽章路徑，後者同時跑 nonce 清理），斷言 P99 < 50ms 且 ≥ 100 RPS。預設略過、不在 CI 執行，因為數字取決於機器；請在閒置的機器上跑。

```bash
PERF_SMOKE=1 dotnet test backend/tests/FunctionalTests/ -c Release \
  --filter "Category=Performance" --logger "console;verbosity=detailed"
```

負載產生器與服務在同一行程、相依服務在本機容器，結果是回歸參考值，不是 production 容量。

## 維運

見 `docs/operations.md`。

## 授權

[Apache License 2.0](LICENSE)。
